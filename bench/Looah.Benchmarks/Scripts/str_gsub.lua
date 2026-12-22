-- gsub over a 64 KB text: a function replacement on every word, then a string replacement with captures.
local text = string.rep("alpha beta gamma delta epsilon ", 2115)

function bench()
  local upper, n = text:gsub("%a+", function(w) return w:upper() end)
  local swapped, m = text:gsub("(%a)(%a*)", "%2%1")
  return #upper + n + #swapped + m
end
