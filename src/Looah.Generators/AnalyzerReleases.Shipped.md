; Shipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

## Release 0.1.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
LUA001 | Looah.Interop | Error | Type has no Lua conversion
LUA002 | Looah.Interop | Error | Class can't be bound to Lua
LUA003 | Looah.Interop | Error | Two members have one Lua name
LUA004 | Looah.Interop | Error | Member can't be bound to Lua
LUA005 | Looah.Interop | Error | Method doesn't fit its metamethod
LUA006 | Looah.Interop | Error | Included member not found
LUA007 | Looah.Interop | Error | Marshaler doesn't fit
LUA008 | Looah.Interop | Error | Type can't be converted to a Lua table
LUA009 | Looah.Interop | Warning | Property copies a collection each time it is read
LUA010 | Looah.Interop | Error | Type can't be a view of a Lua table
LUA011 | Looah.Interop | Error | Enum can't be given to Lua
LUA012 | Looah.Interop | Error | Class can't be a Lua module
LUA013 | Looah.Interop | Error | Interface can't be a Lua contract
LUA014 | Looah.Interop | Error | Class can't be a set of Lua scripts
LUA015 | Looah.Interop | Error | Lua script has a syntax error
LUA016 | Looah.Interop | Error | Lua script isn't UTF-8 text
LUA017 | Looah.Interop | Info | Lua function is too long to compile
