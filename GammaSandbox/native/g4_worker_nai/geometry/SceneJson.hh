#pragma once

#include "SimpleJson.hh"
#include <initializer_list>
#include <string_view>

namespace gs::geometry {
using Json = json::Value;

Json Object(std::initializer_list<std::pair<const std::string, Json>> fields = {});
Json Array();
Json List(std::initializer_list<double> numbers);
Json Number(double value);
Json String(std::string value);
Json Boolean(bool value);
std::string Encode(const Json& value);
Json Decode(std::string_view text);
std::string Sha256(std::string_view bytes);
}
