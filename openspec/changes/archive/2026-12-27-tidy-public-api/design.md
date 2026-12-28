# Design

The layers don't change. The reasons and alternatives are in D-105.

## D1 A static class beside the context

`LuaCallContext` is a `ref struct`, so it can't be cast to an interface that would hide members. `LuaCallSupport` has them as static methods that take the context by `scoped in`, so nothing is copied.

## D2 An interface on the engine

`LuaEngine` is a class, so `ILuaLibrarySupport` can be implemented explicitly. The standard library still uses only what any other library can. What needs no engine is static on the interface.

## D3 The check on documentation

`ApiDocumentTests` reads the XML files beside the assemblies, and looks for the numbers of decisions, rules and designs in what public members say. Maintainers find them in an ordinary comment at the same place.
