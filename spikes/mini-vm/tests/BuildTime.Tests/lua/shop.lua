-- A module with a typed facade (LuaFacade="ShopApi").

---@param item string
---@param count number
---@return number
function price(item, count)
  if item == "apple" then return 0.5 * count end
  return 2 * count
end

---@param name string
---@return string
function greet(name) return "hello " .. name end

---@param n number
---@return boolean
function big(n) return n > 100 end

function internal_helper(x) return x end
