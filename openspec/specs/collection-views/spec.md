# collection-views Specification

## Purpose

Defines how scripts read and change a host's own lists and dictionaries through live views, which members become views, and what a build warns of when a member is copied instead.

## Requirements

### Requirement: Views are live
The system SHALL give scripts a member, parameter or result of type `IList<T>` or `IDictionary<TKey, TValue>`, or one marked `[LuaCollectionView]`, as a view: a value through which they read and change the host's own collection.

#### Scenario: Script changes the host's list
- **WHEN** a script runs `p.items[1] = "rope" p.items[#p.items + 1] = "lamp"`
- **THEN** the host's list has the new first element and one more at its end

#### Scenario: Host changes its list
- **WHEN** a script keeps a view and the host adds an element
- **THEN** the script's next `#v` counts it

#### Scenario: Identity
- **WHEN** a script reads the same member twice
- **THEN** the two views are `rawequal`

#### Scenario: Marked type without an index
- **WHEN** a member marked `[LuaCollectionView]` has a type that is neither a list nor a dictionary
- **THEN** the build fails with an error at the member

### Requirement: List views follow Lua's conventions
The system SHALL index list views from 1, give nil outside them, append only right after the last element, and offer `insert`, `remove` and `iter`.

#### Scenario: Iteration
- **WHEN** a script runs `for i, x in v:iter() do` over a list of three
- **THEN** it gets 1, 2 and 3 with their elements

#### Scenario: Gap
- **WHEN** a script assigns two past the end
- **THEN** it gets an error that names the index, and the list is unchanged

#### Scenario: Wrong type
- **WHEN** a script assigns a string to an element of a list of numbers
- **THEN** it gets an error that names the index and what was expected

### Requirement: Dictionary views read and change entries by key
The system SHALL read, assign, remove (by assigning nil), count and iterate a dictionary's entries through its view.

#### Scenario: Removing
- **WHEN** a script runs `d.key = nil`
- **THEN** the host's dictionary has no such entry

#### Scenario: Entry named as a method
- **WHEN** a dictionary has an entry `iter`
- **THEN** `d.iter` is that entry, and `for k, x in d() do` iterates

### Requirement: Read-only views can't be changed
The system SHALL refuse every change through a view of a read-only collection type, or one marked read-only, and SHALL NOT accept such a view where one that can be changed is expected.

#### Scenario: Assignment
- **WHEN** a script assigns to an element of a read-only view
- **THEN** it gets an error, and the collection is unchanged

#### Scenario: Passed on
- **WHEN** a script passes a read-only view of a list to a method that takes an `IList<T>`
- **THEN** it gets an error

### Requirement: Views and copies are exchangeable
The system SHALL accept a view where a copied collection of the same elements is expected, and a table where a view is expected if a new collection of the type can be made of it.

#### Scenario: View as a copy
- **WHEN** a script passes a view to a method that takes a `List<T>`
- **THEN** the method gets a new list with the same elements

#### Scenario: Table as a collection
- **WHEN** a script assigns `{ "rope" }` to a property of type `IList<string>`
- **THEN** the property is a new list with that element

### Requirement: Using a view allocates nothing
The system SHALL read and assign existing elements of a list view, and of a view of a string-keyed `Dictionary` by short keys, without allocating, apart from what an element itself needs.

#### Scenario: Steady state
- **WHEN** a script reads and assigns numbers in a list view and in a dictionary view by string keys in a loop
- **THEN** no bytes are allocated

### Requirement: Properties that copy are warned about
The system SHALL report a build warning for a bound property that copies a collection each time it is read, which a host can suppress for one member.

#### Scenario: Copied list
- **WHEN** a bound property is a `List<T>` without `[LuaCollectionView]`
- **THEN** the build gives warning LUA009 at the property

#### Scenario: Suppressed
- **WHEN** the property is inside `#pragma warning disable LUA009`
- **THEN** there is no warning
