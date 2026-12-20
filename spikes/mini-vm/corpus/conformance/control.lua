local s = 0
for i = 1, 10 do s = s + i end
print(s)
for i = 10, 1, -3 do print(i) end
for i = 1, 0 do print("never") end
for i = 0.5, 2, 0.5 do print(i) end
local n = 0
while n < 5 do n = n + 1 end
print(n)
local i = 0
while true do
  i = i + 1
  if i > 3 then break end
end
print(i)
for j = 1, 100 do
  if j == 4 then print("break at", j) break end
end
local function sign(x)
  if x < 0 then return -1 elseif x == 0 then return 0 else return 1 end
end
print(sign(-5), sign(0), sign(9))
do local scoped = 1; print(scoped) end
print(scoped)
