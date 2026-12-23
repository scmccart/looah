-- The runner's fixture for a script with both a .puc and a .luajit (both recorders): the .luajit wins, which shows in
-- the name the uncaught error's line starts with.
print("recorded from both", 1 + 1)
error("uncaught")
