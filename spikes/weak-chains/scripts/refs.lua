-- Run under lua5.1 and LuaJIT: is the chain kept once its head is dropped, how fast is a collection, and does a
-- value that refers to its own key keep the entry?
local N = tonumber(arg and arg[1]) or 20000
local function count(t) local n = 0 for _ in pairs(t) do n = n + 1 end return n end
local function chain(hold) local k = {} local root = k
  for i = 1, N do local n = {} hold[k] = n; k = n end return root end
local hold = setmetatable({}, {__mode = "k"})
local root = chain(hold)
local t = os.clock(); collectgarbage(); collectgarbage()
print(("%d links, head kept: %d entries, two collections %.1f ms"):format(N, count(hold), (os.clock() - t) * 1000))
root = nil
for i = 1, 4 do collectgarbage() print("head dropped, collection " .. i .. ": " .. count(hold)) end
local own = setmetatable({}, {__mode = "k"})
for i = 1, 100 do local k = {} own[k] = {k} end
collectgarbage() collectgarbage()
print("values that refer to their key: " .. count(own) .. " of 100 left")
for i = 1, 100 do local k = {} own[k] = {} end
collectgarbage() collectgarbage()
print("plus 100 whose value doesn't: " .. count(own))
