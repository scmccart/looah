-- needs: os
-- os.remove, os.rename, os.tmpname, os.getenv, os.execute and os.exit (add-host-libraries task 4.2), in the empty
-- directory the recorder runs each script in, which the runner gives as an empty in-memory file system. Files are
-- made with os.tmpname, so the script needs no io. os.tmpname's name isn't printed: PUC-Rio's is an absolute /tmp
-- path, looah's the port's relative one (a divergence by design, D5). os.execute shows only the status of a command
-- that exits 0; the runner has no shell. os.exit(true) is in luajit/os/exit.lua: LuaJIT exits with it, where 5.1
-- wants a number (add-luajit-extensions 1.3).
local function show(...)
  local t = {}
  for i = 1, select("#", ...) do t[#t + 1] = tostring((select(i, ...))) end
  print(table.concat(t, " "))
end

-- remove and rename: true, or nil, the path the script wrote and the error, and its number.
show(os.remove("missing.txt"))
show(os.remove(12))
show(os.rename("missing.txt", "other.txt"))
show(os.rename("nowhere/x.txt", "y.txt"))

-- tmpname creates an empty file under a name no other file has; it can be renamed over another and removed.
-- Failures on those names show only the error number, since the message holds the name.
local function status(ok, _, code) return ok, code end
local n1, n2 = os.tmpname(), os.tmpname()
show(type(n1), n1 ~= n2)
show(os.rename(n1, "a.txt"))
show(status(os.rename(n1, "b.txt")))
show(os.rename("a.txt", "b.txt"))
show(os.rename(n2, "b.txt"))
show(os.remove("a.txt"))
show(os.remove("b.txt"))
show(os.remove("b.txt"))
show(status(os.remove(n2)))

-- getenv: the recorder sets LOOAH_CONFORMANCE=1, and nothing below.
show(os.getenv("LOOAH_CONFORMANCE"), os.getenv("LOOAH_CONFORMANCE_UNSET"), os.getenv(5))

-- execute: a command's status.
show(os.execute("exit 0"))

-- Argument errors.
show(pcall(os.remove))
show(pcall(os.remove, {}))
show(pcall(os.rename, "a"))
show(pcall(os.rename, {}, {}))
show(pcall(os.rename, "a", {}))
show(pcall(os.getenv))
show(pcall(os.getenv, {}))
show(pcall(os.execute, {}))
show(pcall(os.exit, {}))
show(pcall(os.exit, "x"))

-- exit ends the script, inside protected calls too; nothing after it runs.
print("before exit")
pcall(function() os.exit(0) end)
print("after exit")
