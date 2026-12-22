local tostring = tostring
module(...)
private = nil
function where() return tostring(_NAME) .. " in " .. tostring(_PACKAGE) end
