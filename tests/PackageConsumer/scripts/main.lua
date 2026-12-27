local greet = require("greet")

player.health = 5
player:heal(3)
return greet.text(player.health)
