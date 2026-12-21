-- A shipped script that a mod may replace at run time.
local quests = {}
function quests.reward(level) return level * 10 end
quests.origin = "shipped"
return quests
