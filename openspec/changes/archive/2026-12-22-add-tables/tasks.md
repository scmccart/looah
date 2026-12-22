# Tasks

## 1. Array and node storage

- [x] 1.1 Define `LuaTable`'s API (get, set, length, next, presize, enumerate) and shared access helpers (design D1); verify it builds and `TableTests` for an empty table pass
- [x] 1.2 Implement the array and node parts with Lua 5.1's sizing rules, dead keys and border search (D3); verify `TableTests` covers every `lua-tables` scenario on keys, removal, length and traversal, including the 20 recorded borders
- [x] 1.3 Port the random model test: 40,000 operations on integer, fractional, string, boolean and object keys against a dictionary, from fixed seeds; verify values, borders and traversal agree across every resize

## 2. Shapes

- [x] 2.1 Implement shapes with weak transitions and per-engine limits (D2); verify `ShapeTests` covers transitions, fallback at each limit, mixed array and record tables, and nil assignment
- [x] 2.2 Run the model test and every table test with shapes forced on and off; verify identical results
- [x] 2.3 Verify the record-size and layout-flood scenarios with `AllocationTests.Records` and `ShapeTests.Dropped_layouts_are_collected`

## 3. Metatables

- [x] 3.1 Implement the metatable slot and metamethod cache (D4); verify `MetatableCacheTests` for present, absent, later added, replaced and removed metamethods

## 4. Weak tables

- [x] 4.1 Implement the weak store and the switch to it when a metatable is set (D5); verify `WeakTableTests` covers every `weak-tables` scenario
- [x] 4.2 Verify handles are freed after sweeping and after dropping 100,000 weak tables, using a debug-only handle count

## 5. Performance

- [x] 5.1 Benchmark array, record, dictionary, method-lookup and churn workloads against the spike's layouts and MoonSharp, NLua and Lua-CSharp tables, with a full job; verify results are recorded and no workload is more than 5% slower than the best spike layout, or the reason is explained (NLua left out: its tables are native Lua behind P/Invoke, so it is compared on scripts in add-interpreter; D-021)
- [x] 5.2 Update D-021, D-023 and D-038 and the enforcement table; verify each cites the new numbers
