#pragma once

#include <string>
#include <map>
#include <vector>
#include <sstream>
#include <cctype>
#include <stdexcept>

namespace json {

enum class Type { Null, Boolean, Number, String, Object, Array };

struct Value {
    Type type = Type::Null;
    bool bool_val = false;
    double num_val = 0.0;
    std::string str_val;
    std::map<std::string, Value> obj_val;
    std::vector<Value> arr_val;

    bool is_null() const { return type == Type::Null; }
    bool is_object() const { return type == Type::Object; }
    bool is_array() const { return type == Type::Array; }

    const Value& operator[](const std::string& key) const {
        static Value null_val;
        if (type != Type::Object) return null_val;
        auto it = obj_val.find(key);
        return (it != obj_val.end()) ? it->second : null_val;
    }

    const Value& operator[](size_t index) const {
        static Value null_val;
        if (type != Type::Array || index >= arr_val.size()) return null_val;
        return arr_val[index];
    }

    size_t size() const {
        if (type == Type::Array) return arr_val.size();
        if (type == Type::Object) return obj_val.size();
        return 0;
    }

    bool has(const std::string& key) const {
        return (type == Type::Object) && (obj_val.find(key) != obj_val.end());
    }

    std::string get_string(const std::string& def = "") const {
        return (type == Type::String) ? str_val : def;
    }

    double get_double(double def = 0.0) const {
        return (type == Type::Number) ? num_val : def;
    }

    long long get_int64(long long def = 0) const {
        return (type == Type::Number) ? static_cast<long long>(num_val) : def;
    }

    int get_int(int def = 0) const {
        return (type == Type::Number) ? static_cast<int>(num_val) : def;
    }

    bool get_bool(bool def = false) const {
        return (type == Type::Boolean) ? bool_val : def;
    }
};

class Parser {
public:
    static Value parse(const std::string& str) {
        size_t idx = 0;
        skip_ws(str, idx);
        return parse_val(str, idx);
    }

private:
    static void skip_ws(const std::string& s, size_t& i) {
        while (i < s.size() && (std::isspace(static_cast<unsigned char>(s[i])) || s[i] == ',')) {
            ++i;
        }
    }

    static Value parse_val(const std::string& s, size_t& i) {
        skip_ws(s, i);
        if (i >= s.size()) return Value{};

        char c = s[i];
        if (c == '{') return parse_obj(s, i);
        if (c == '[') return parse_arr(s, i);
        if (c == '"') return parse_str(s, i);
        if (c == 't' || c == 'f') return parse_bool(s, i);
        if (c == 'n') return parse_null(s, i);
        if (c == '-' || std::isdigit(static_cast<unsigned char>(c))) return parse_num(s, i);

        return Value{};
    }

    static Value parse_obj(const std::string& s, size_t& i) {
        Value v;
        v.type = Type::Object;
        ++i; // skip '{'

        while (i < s.size()) {
            skip_ws(s, i);
            if (i < s.size() && s[i] == '}') {
                ++i;
                break;
            }

            Value key_v = parse_val(s, i);
            skip_ws(s, i);
            if (i < s.size() && s[i] == ':') ++i;

            Value val_v = parse_val(s, i);
            if (key_v.type == Type::String) {
                v.obj_val[key_v.str_val] = val_v;
            }
        }
        return v;
    }

    static Value parse_arr(const std::string& s, size_t& i) {
        Value v;
        v.type = Type::Array;
        ++i; // skip '['

        while (i < s.size()) {
            skip_ws(s, i);
            if (i < s.size() && s[i] == ']') {
                ++i;
                break;
            }
            v.arr_val.push_back(parse_val(s, i));
        }
        return v;
    }

    static Value parse_str(const std::string& s, size_t& i) {
        Value v;
        v.type = Type::String;
        ++i; // skip opening '"'

        std::string res;
        while (i < s.size()) {
            char c = s[i++];
            if (c == '"') break;
            if (c == '\\' && i < s.size()) {
                char esc = s[i++];
                if (esc == 'n') res += '\n';
                else if (esc == 't') res += '\t';
                else res += esc;
            } else {
                res += c;
            }
        }
        v.str_val = res;
        return v;
    }

    static Value parse_num(const std::string& s, size_t& i) {
        Value v;
        v.type = Type::Number;
        size_t start = i;
        if (i < s.size() && (s[i] == '-' || s[i] == '+')) ++i;
        while (i < s.size() && (std::isdigit(static_cast<unsigned char>(s[i])) || s[i] == '.' || s[i] == 'e' || s[i] == 'E' || s[i] == '-' || s[i] == '+')) {
            ++i;
        }
        v.num_val = std::stod(s.substr(start, i - start));
        return v;
    }

    static Value parse_bool(const std::string& s, size_t& i) {
        Value v;
        v.type = Type::Boolean;
        if (s.compare(i, 4, "true") == 0) {
            v.bool_val = true;
            i += 4;
        } else if (s.compare(i, 5, "false") == 0) {
            v.bool_val = false;
            i += 5;
        }
        return v;
    }

    static Value parse_null(const std::string& s, size_t& i) {
        if (s.compare(i, 4, "null") == 0) i += 4;
        return Value{};
    }
};

} // namespace json
