-- Frame workload driven by the host (InteropWorkload): each frame the host passes every entity to score(),
-- as a copied table, a userdata view or a table view. Not run by puc-lua.ps1: it needs the host.
function score(p)
  return p.x * 2 + p.y + p.hp
end
