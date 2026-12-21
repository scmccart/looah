-- A tail-called method (tail-call spike): `return self:down(n - 1)` reuses the frame like any other tail call.
local obj = { hits = 0 }
function obj:down(n)
  if n == 0 then return self.hits end
  self.hits = self.hits + 1
  return self:down(n - 1)
end
print("method", obj:down(1000000))
