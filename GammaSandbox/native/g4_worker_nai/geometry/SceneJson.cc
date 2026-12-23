#include "SceneJson.hh"

#include <charconv>
#include <cmath>
#include <cstdint>
#include <limits>
#include <stdexcept>

#ifdef _WIN32
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <bcrypt.h>
#else
#include <openssl/sha.h>
#endif

namespace gs::geometry {
Json Object(std::initializer_list<std::pair<const std::string, Json>> fields) {
    Json result;
    result.type = json::Type::Object;
    result.obj_val = fields;
    return result;
}
Json Array() {
    Json result;
    result.type = json::Type::Array;
    return result;
}
Json Number(double value) {
    if (!std::isfinite(value)) throw std::runtime_error("Non-finite geometry value");
    Json result;
    result.type = json::Type::Number;
    result.num_val = value == 0 ? 0 : value;
    return result;
}
Json List(std::initializer_list<double> numbers) {
    auto result = Array();
    for (double n : numbers) result.arr_val.push_back(Number(n));
    return result;
}
Json String(std::string value) {
    Json result;
    result.type = json::Type::String;
    result.str_val = std::move(value);
    return result;
}
Json Boolean(bool value) {
    Json result;
    result.type = json::Type::Boolean;
    result.bool_val = value;
    return result;
}

namespace {
constexpr char hex[] = "0123456789ABCDEF";

void Quote(std::string& buffer, std::string_view value) {
    buffer += '"';
    for (unsigned char c : value) {
        if (c == '"' || c == '\\') buffer += '\\';
        if (c < 32) {
            buffer += "\\u00";
            buffer += hex[c >> 4];
            buffer += hex[c & 15];
        } else buffer += static_cast<char>(c);
    }
    buffer += '"';
}
void Append(std::string& buffer, const Json& value) {
    switch (value.type) {
    case json::Type::Null: buffer += "null"; break;
    case json::Type::Boolean: buffer += value.bool_val ? "true" : "false"; break;
    case json::Type::String: Quote(buffer, value.str_val); break;
    case json::Type::Number: {
        char digits[40];
        const auto number = Number(value.num_val).num_val;
        const bool exactInteger = std::abs(number) <= 9007199254740991.0 && std::trunc(number) == number;
        auto written = exactInteger
            ? std::to_chars(digits, digits + sizeof(digits), static_cast<int64_t>(number))
            : std::to_chars(digits, digits + sizeof(digits), number, std::chars_format::scientific, 16);
        if (written.ec != std::errc{}) throw std::runtime_error("Cannot encode number");
        buffer.append(digits, written.ptr);
        break;
    }
    case json::Type::Object: {
        buffer += '{';
        bool first = true;
        for (const auto& [key, member] : value.obj_val) {
            if (!first) buffer += ',';
            first = false;
            Quote(buffer, key);
            buffer += ':';
            Append(buffer, member);
        }
        buffer += '}';
        break;
    }
    case json::Type::Array: {
        buffer += '[';
        bool first = true;
        for (const auto& member : value.arr_val) {
            if (!first) buffer += ',';
            first = false;
            Append(buffer, member);
        }
        buffer += ']';
        break;
    }
    }
}

// The acquisition parser accepts legacy, loose input. The one-shot package reader
// requires bounded, unambiguous JSON and passes the decoded values to SimConfig.
class Reader {
public:
    explicit Reader(std::string_view text) : input(text) {}

    Json Read() {
        auto value = ReadValue(0);
        Space();
        if (!input.empty()) Invalid();
        return value;
    }

private:
    std::string_view input;
    size_t nodes = 0;
    [[noreturn]] static void Invalid() { throw std::runtime_error("Invalid or oversized request JSON"); }

    char Peek() const { return input.empty() ? '\0' : input.front(); }
    char Take() {
        if (input.empty()) Invalid();
        const char c = input.front();
        input.remove_prefix(1);
        return c;
    }
    bool Consume(char c) {
        if (input.empty() || Peek() != c) return false;
        Take();
        return true;
    }
    void Require(char c) { if (!Consume(c)) Invalid(); }
    void Space() {
        while (Peek() == ' ' || Peek() == '\n' || Peek() == '\r' || Peek() == '\t') Take();
    }
    void Literal(std::string_view literal) {
        if (input.substr(0, literal.size()) != literal) Invalid();
        input.remove_prefix(literal.size());
    }
    static bool Digit(char c) { return c >= '0' && c <= '9'; }
    void Digits() {
        if (!Digit(Peek())) Invalid();
        while (Digit(Peek())) Take();
    }
    Json ReadNumber() {
        const auto start = input;
        Consume('-');
        if (!Consume('0')) Digits();
        if (Consume('.')) Digits();
        if (Consume('e') || Consume('E')) {
            if (!Consume('+')) Consume('-');
            Digits();
        }
        double value{};
        const auto end = start.data() + (start.size() - input.size());
        auto parsed = std::from_chars(start.data(), end, value, std::chars_format::general);
        if (parsed.ec != std::errc{} || parsed.ptr != end) Invalid();
        return Number(value);
    }
    unsigned HexCode() {
        unsigned value = 0;
        for (int i = 0; i < 4; ++i) {
            const char c = Take();
            value *= 16;
            if (Digit(c)) value += c - '0';
            else if (c >= 'a' && c <= 'f') value += c - 'a' + 10;
            else if (c >= 'A' && c <= 'F') value += c - 'A' + 10;
            else Invalid();
        }
        return value;
    }
    static void Utf8(std::string& value, unsigned code) {
        if (code < 0x80) { value += static_cast<char>(code); return; }
        const int trailing = code < 0x800 ? 1 : code < 0x10000 ? 2 : 3;
        const unsigned prefix = trailing == 1 ? 0xC0 : trailing == 2 ? 0xE0 : 0xF0;
        value += static_cast<char>(prefix | (code >> (trailing * 6)));
        for (int i = trailing - 1; i >= 0; --i)
            value += static_cast<char>(0x80 | ((code >> (i * 6)) & 0x3F));
    }
    std::string ReadString() {
        Require('"');
        std::string value;
        for (unsigned char c = Take(); c != '"'; c = Take()) {
            if (value.size() >= 4096 || c < 32) Invalid();
            if (c >= 0x80) {
                const int trailing = c < 0xC2 ? 0 : c < 0xE0 ? 1 : c < 0xF0 ? 2 : c <= 0xF4 ? 3 : 0;
                if (trailing == 0) Invalid();
                unsigned code = c & (0x7F >> (trailing + 1));
                for (int i = 0; i < trailing; ++i) {
                    const unsigned char next = Take();
                    if ((next & 0xC0) != 0x80) Invalid();
                    code = (code << 6) | (next & 0x3F);
                }
                if (code < (trailing == 1 ? 0x80u : trailing == 2 ? 0x800u : 0x10000u) ||
                    code > 0x10FFFF || (code >= 0xD800 && code <= 0xDFFF)) Invalid();
                Utf8(value, code);
            } else if (c != '\\') value += static_cast<char>(c);
            else {
                switch (const char esc = Take()) {
                case '"': case '\\': case '/': value += esc; break;
                case 'b': value += '\b'; break;
                case 'f': value += '\f'; break;
                case 'n': value += '\n'; break;
                case 'r': value += '\r'; break;
                case 't': value += '\t'; break;
                case 'u': {
                    unsigned code = HexCode();
                    if (code >= 0xD800 && code <= 0xDBFF) {
                        Literal("\\u");
                        const unsigned low = HexCode();
                        if (low < 0xDC00 || low > 0xDFFF) Invalid();
                        code = 0x10000 + ((code - 0xD800) << 10) + (low - 0xDC00);
                    } else if (code >= 0xDC00 && code <= 0xDFFF) Invalid();
                    Utf8(value, code);
                    break;
                }
                default: Invalid();
                }
            }
        }
        return value;
    }
    Json ReadValue(int depth) {
        if (depth > 24 || ++nodes > 80000) Invalid();
        Space();
        if (Consume('{')) {
            auto value = Object();
            Space();
            if (Consume('}')) return value;
            do {
                Space();
                auto key = ReadString();
                Space();
                Require(':');
                auto member = ReadValue(depth + 1);
                if (!value.obj_val.emplace(std::move(key), std::move(member)).second) Invalid();
                Space();
            } while (Consume(','));
            Require('}');
            return value;
        }
        if (Consume('[')) {
            auto value = Array();
            Space();
            if (Consume(']')) return value;
            do {
                value.arr_val.push_back(ReadValue(depth + 1));
                Space();
            } while (Consume(','));
            Require(']');
            return value;
        }
        if (Peek() == '"') return String(ReadString());
        if (Peek() == 't') { Literal("true"); return Boolean(true); }
        if (Peek() == 'f') { Literal("false"); return Boolean(false); }
        if (Peek() == 'n') { Literal("null"); return {}; }
        return ReadNumber();
    }
};
}

std::string Encode(const Json& value) {
    std::string result;
    Append(result, value);
    return result;
}
Json Decode(std::string_view text) { return Reader(text).Read(); }

std::string Sha256(std::string_view bytes) {
    unsigned char hash[32]{};
#ifdef _WIN32
    if (bytes.size() > std::numeric_limits<ULONG>::max() ||
        BCryptHash(BCRYPT_SHA256_ALG_HANDLE, nullptr, 0,
                   reinterpret_cast<PUCHAR>(const_cast<char*>(bytes.data())),
                   static_cast<ULONG>(bytes.size()), hash, sizeof(hash)) < 0)
        throw std::runtime_error("SHA-256 failed");
#else
    if (!SHA256(reinterpret_cast<const unsigned char*>(bytes.data()), bytes.size(), hash))
        throw std::runtime_error("SHA-256 failed");
#endif
    std::string result;
    result.reserve(64);
    for (unsigned char b : hash) {
        result += hex[b >> 4];
        result += hex[b & 15];
    }
    return result;
}
}
