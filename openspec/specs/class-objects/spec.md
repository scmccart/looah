# class-objects Specification

## Purpose

Give scripts the host's classes themselves: their static members, constructors and generic methods, and enums as tables, without letting one script change them for others.

## Requirements

### Requirement: Class objects offer static members
The system SHALL give each binding a class object, through which scripts reach the static members the host marks or includes and no others.

#### Scenario: Static members
- **WHEN** a class has a marked static method `Spawn(string)`, static property `Limit` and constant `MaxLevel`, and the host sets the global `Player` to its class object
- **THEN** scripts call `Player.spawn("a")`, read and assign `Player.limit`, and read `Player.max_level`

#### Scenario: Unmarked member
- **WHEN** a script reads a static member that isn't marked
- **THEN** it gets nil

#### Scenario: Static members aren't inherited
- **WHEN** `Boss` derives from `Monster`, and only `Monster` has a marked static member `count` and a marked constructor
- **THEN** `Boss.count` and `Boss.new` are nil

### Requirement: Scripts can't change class objects
The system SHALL refuse a script's attempt to add, replace or remove a member of a class object, or to replace its metatable.

#### Scenario: Replaced constructor
- **WHEN** a script runs `Player.new = function() end`
- **THEN** it gets an error, and `Player.new` still makes a `Player`

#### Scenario: Static property without a setter
- **WHEN** a script assigns to a constant or read-only static member
- **THEN** it gets an error that names the member and the class

### Requirement: Constructors are called through new
The system SHALL offer marked constructors as the class object's `new`, overloaded as methods are.

#### Scenario: Overloaded constructors
- **WHEN** `Player()` and `Player(string name, int level = 1)` are marked and a script calls `Player.new()` and `Player.new("a")`
- **THEN** each reaches its constructor, and the results are bound objects

#### Scenario: Class that can't be constructed
- **WHEN** a marked constructor belongs to an abstract class, or leaves `required` members unset
- **THEN** the build fails with an error at the constructor

### Requirement: Classes the host doesn't own have class objects
The system SHALL let a binding class include static members and constructors of the class it binds, and add static functions of its own.

#### Scenario: Included and added
- **WHEN** a binding of `Version` includes `new` and marks its own static method `Newest()` with `[LuaMember(Static = true)]`
- **THEN** scripts call `Version.new(1, 2)` and `Version.newest()`

### Requirement: Enums become tables
The system SHALL generate, for an enum marked `[LuaEnum]`, a method that makes a table of its members' names and values.

#### Scenario: Names and values
- **WHEN** `Color` has `Red = 1` and `DarkBlue = 5`, and the host sets the global `Color` to `ColorLua.CreateTable(engine)`
- **THEN** scripts read `Color.red` as 1 and `Color.dark_blue` as 5, pass them where a `Color` is expected, and walk them with `pairs`

#### Scenario: Two members with one name
- **WHEN** two members of the enum get the same Lua name
- **THEN** the build fails with an error that names both

### Requirement: Generic methods are bound for listed types
The system SHALL bind a generic method for each list of types its `[LuaGeneric]` attributes give, and pick one by the call's leading arguments: a class object or a type's name.

#### Scenario: Type argument
- **WHEN** `Get<T>()` is marked for `Health` and `int`, and a script calls `e:get(Health)` and `e:get("int")`
- **THEN** each call reaches the method closed for that type

#### Scenario: Unknown type
- **WHEN** the script passes another value as the type argument
- **THEN** it gets an error that lists the types it can pass

#### Scenario: No types
- **WHEN** a generic method is marked `[LuaMember]` without `[LuaGeneric]`, or with types that don't fit its parameters and constraints
- **THEN** the build fails with an error at the method
