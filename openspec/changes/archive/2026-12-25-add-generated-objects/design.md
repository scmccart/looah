# Design

## Context

The runtime contract exists (D-085). The marshaler spike proved generated code as fast as hand-written (D-013, D-014, D-016), on stand-ins, with a generator that isn't to be ported as it is: it reported an error without a location, resolved types while printing, and emitted all objects in one step. Governing rules: pure-core R1 and R4–R8, engine R2, R5, R7 and R9, types-and-errors R4 and R5, testing R5, R6 and R9.

## Goals / Non-Goals

**Goals:** a generated binding equal to the hand-written one in time and bytes; every refusal a located build error; a pipeline that caches.

**Non-Goals:** choosing a binding for a type the generator hasn't seen; code fixes.

## Decisions

### D1. The binding is a nested class, or the marked class itself
`[LuaObject] partial class Player` gets a nested `LuaBinding`, which can reach private members marked `[LuaMember]`. For a class the host doesn't own, `[LuaBinding(typeof(Monster))] partial class MonsterBinding` becomes the binding: `[LuaInclude(nameof(Monster.Species))]` picks members, and static methods marked `[LuaMember]` or `[LuaProperty]` add ones that take the object first.

Only marked members are reachable. A class that is generic, or nested in one that isn't partial, is refused.

### D2. Names are snake_case by default
`MaxHealth` → `max_health`, `HTTPServer` → `http_server`, `X2` → `x2`: a break goes before an upper-case letter that follows a lower-case letter or digit, or that starts a word after a run of capitals. The user chose this default. An explicit name wins. `[assembly: LuaNaming(...)]` picks `AsDeclared` or `CamelCase`. Type names stay as declared. Two members with one name are an error that names both.

### D3. A derived binding extends its base's
A derived class's binding names the binding of its nearest marked base class. It looks there for a member it doesn't define itself, and has the base's operators unless it defines its own. The base's binding accepts userdata of a binding that extends it. This settles what D-085 left open. Two rules keep it from exposing what a binding hides:
- **A derived binding can't redefine a member.** A script could pass the object through the base's binding and use the member it has there, so a redefinition that narrows would be no protection. It is a build error, and an exception from a binding written by hand. An override of a marked member needs no mark. Metamethods can be redefined.
- **A binding that extends another can't show an object whose own binding (D4) extends it too.** Passed through the shared one, the object would come back under its own binding, with what the first one hides. That is a build error where the bound class is a `[LuaObject]`, and an exception from `ToLua` where only the object's class is. A binding that hides members therefore extends nothing.

Also:
- For a class the host doesn't own, `[LuaBinding(Extends = typeof(...))]` says so. It isn't implied, as a binding may be there to show less.
- **Cost:** one comparison more, only after the exact match fails, and the last binding accepted is kept. An inherited member takes one more table lookup per class between.
- **Alternative:** generating the inherited members again. A base's private marked members can't be reached from the derived binding, and the code grows with each class.

### D4. An owned object crosses under its own type's binding
Each `[LuaObject]` class implements the interface `ILuaObject` explicitly, with one method that gives its binding. When a binding meets an object it holds no userdata for, it hands it to the object's own binding if that one extends it. A `Mage` returned as `Player` is therefore a `Mage` to scripts, and the same userdata as when returned as `Mage`. No type switch and no reflection.
- A binding the object's own doesn't extend, such as one that hides members, still shows only what it defines.
- A derived class without the attribute crosses under its base's binding.
- Bindings of classes the host doesn't own have no such interface. An object given out under two of them is two values, even if one extends the other.
- **Alternative:** the declared type's binding. One object would then be two table keys.

### D5. Conversions
A parameter, property or result converts by the first that applies: `[LuaMarshal]` on it, an assembly `[LuaMarshaler]`, a `[LuaObject]` class, a class with a `[LuaBinding]` in the assembly, then `LuaConvert<T>` for the types it supports. Anything else is an error at the member. A reference type marked nullable accepts nil, and one that isn't refuses it.

`ILuaMarshaler<T>`'s methods are static abstract and take the engine, which strings need. A method whose only parameter is `ref LuaCallContext` and that returns `int` is used as it is.

### D6. The pipeline
Each marked class becomes an equatable model with no symbols (pure-core R5). A separate step collects the assembly's `[LuaBinding]` classes. A pure step resolves names and conversions and finds every diagnostic, and only then is text printed (R6), one file per class. Runtime names used in the output are in one file (R8).

### D7. Overloads wait
A second method with the same Lua name is an error that says so, until `add-generated-method-shapes`.

## Failure cases

| Case | Result |
| --- | --- |
| Not partial, generic, a struct, static | build error at the class |
| Member of a type with no conversion, unsupported parameter, clashing names, wrong metamethod signature | build error at the member |
| Marked member that scripts couldn't use (a property with no accessor) | build error at the member |
| Wrong argument from a script | Lua error, as with a hand-written binding |

## Risks

- **Changing a type in another file must refresh the models that use it.** → A test adds an attribute elsewhere and checks the output, beside the test that an unrelated edit reuses it.
- **Generated code compiles under the host's settings.** → Tests compile it with nullable on and off, warnings as errors, and without implicit usings, and check that it uses no banned type (D-081).
- **Attributes chosen too early.** → No packages are published, so they can still change.
