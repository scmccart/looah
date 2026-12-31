# Changelog

## 0.1.0 (2026-12-31)


### ⚠ BREAKING CHANGES

* **runtime:** run scripts and share globals in one call, a time limit, final disposal ([#77](https://github.com/scmccart/looah/issues/77))
* **runtime:** settle the public API before the first release ([#76](https://github.com/scmccart/looah/issues/76))
* **interop:** bind overloads, and optional, out, ref, params and span parameters ([#54](https://github.com/scmccart/looah/issues/54))
* **interop:** give scripts live views of the host's lists and dictionaries ([#51](https://github.com/scmccart/looah/issues/51))
* **interop:** convert .NET types and collections to and from Lua tables ([#50](https://github.com/scmccart/looah/issues/50))
* **interop:** bind .NET objects to Lua with per-engine bindings ([#48](https://github.com/scmccart/looah/issues/48))
* **runtime:** pass the official Lua 5.1 suite and bound what scripts can use ([#45](https://github.com/scmccart/looah/issues/45))
* **stdlib:** add LuaJIT 2.1 extensions: goto, bit, new escapes and library additions ([#43](https://github.com/scmccart/looah/issues/43))
* **stdlib:** add the table and math libraries, with a seeded engine generator ([#39](https://github.com/scmccart/looah/issues/39))
* **stdlib:** add the string library, with bounded patterns and string.format ([#38](https://github.com/scmccart/looah/issues/38))
* **runtime:** add coroutines, yielding host functions and typed calls ([#36](https://github.com/scmccart/looah/issues/36))
* **stdlib:** add the base library, conformance corpus and sandbox checks ([#34](https://github.com/scmccart/looah/issues/34))

### Features

* **generators:** compile Lua scripts to C# at build time, with [LuaScripts] ([#66](https://github.com/scmccart/looah/issues/66)) ([bbe3113](https://github.com/scmccart/looah/commit/bbe31138916b8941ec5d5560493982110f03eb2b))
* **interop:** bind .NET objects to Lua with per-engine bindings ([#48](https://github.com/scmccart/looah/issues/48)) ([af22d00](https://github.com/scmccart/looah/commit/af22d002fff3f682462933e8e0dff9af96dea193))
* **interop:** bind overloads, and optional, out, ref, params and span parameters ([#54](https://github.com/scmccart/looah/issues/54)) ([28bf20b](https://github.com/scmccart/looah/commit/28bf20bd1a7ffb9635ead54a4b0e5b4b6e21fd27))
* **interop:** contract methods can return tasks, which run as jobs of a scheduler ([#81](https://github.com/scmccart/looah/issues/81)) ([518f86b](https://github.com/scmccart/looah/commit/518f86b0f812667b7a48d1dc60da3bed6f6c12d0))
* **interop:** convert .NET types and collections to and from Lua tables ([#50](https://github.com/scmccart/looah/issues/50)) ([1bfa42a](https://github.com/scmccart/looah/commit/1bfa42ad06e2b7871225d8a9e2c850002847e416))
* **interop:** generate bindings of .NET classes from attributes ([#49](https://github.com/scmccart/looah/issues/49)) ([e2e132a](https://github.com/scmccart/looah/commit/e2e132afc5ae7212f9a375fda52130a38590a473))
* **interop:** generate Lua libraries from classes marked [LuaModule] ([#57](https://github.com/scmccart/looah/issues/57)) ([6595296](https://github.com/scmccart/looah/commit/6595296f3a772d092e7e742d2e36a6e883330c80))
* **interop:** give hosts typed live views of Lua tables ([#52](https://github.com/scmccart/looah/issues/52)) ([c0e1cc9](https://github.com/scmccart/looah/commit/c0e1cc9a26be115b9d357021765e8911ab872ad2))
* **interop:** give scripts class objects, constructors, enums and generic methods ([#55](https://github.com/scmccart/looah/issues/55)) ([a808fc5](https://github.com/scmccart/looah/commit/a808fc575607e22479d46570a08e4b77e2ad8fe4))
* **interop:** give scripts live views of the host's lists and dictionaries ([#51](https://github.com/scmccart/looah/issues/51)) ([c40b24c](https://github.com/scmccart/looah/commit/c40b24cda95889f6bce13ceebfe4497714166ba7))
* **interop:** jobs that wait for time and .NET tasks, and async methods for scripts ([#59](https://github.com/scmccart/looah/issues/59)) ([89bf98c](https://github.com/scmccart/looah/commit/89bf98cc08563b4ac1c887f0e5d9d071b26ce7d7))
* **interop:** let scripts handle .NET events and pass callbacks ([#56](https://github.com/scmccart/looah/issues/56)) ([c91c994](https://github.com/scmccart/looah/commit/c91c99405d04e0ad2f75476163cd09b16c14ed6f))
* **interop:** use a Lua table as a .NET interface with [LuaContract] ([#58](https://github.com/scmccart/looah/issues/58)) ([99c0046](https://github.com/scmccart/looah/commit/99c00461f1a695efeb231cb6b78a82771673cac4))
* **parser:** add LuaJIT 3's syntax: ?:, ??, ?., compound assignment, continue, const ([#61](https://github.com/scmccart/looah/issues/61)) ([9bf284a](https://github.com/scmccart/looah/commit/9bf284ab35f77b708b225292a4a05e9b1fa2a6a0))
* **parser:** add the Lua 5.1 front end: lexer, parser and register compiler ([#29](https://github.com/scmccart/looah/issues/29)) ([d940155](https://github.com/scmccart/looah/commit/d940155d2dbb2ad6900b9d4b3a1ca25612ce7c8d))
* publish the NuGet packages Looah and Looah.IlTier ([#68](https://github.com/scmccart/looah/issues/68)) ([0834a52](https://github.com/scmccart/looah/commit/0834a52de509569bd81834d53e29ca9d4a5785d4))
* **runtime:** add coroutines, yielding host functions and typed calls ([#36](https://github.com/scmccart/looah/issues/36)) ([17f7cd1](https://github.com/scmccart/looah/commit/17f7cd173c3d4c1fe635cd013c6cf513c183c174))
* **runtime:** add Lua tables with shapes, metamethod cache and weak tables ([#32](https://github.com/scmccart/looah/issues/32)) ([f75fa33](https://github.com/scmccart/looah/commit/f75fa33b68e7abc4449078d6a054a1551b951bc3))
* **runtime:** add LuaValue, LuaString and the engine string cache ([#31](https://github.com/scmccart/looah/issues/31)) ([0dd22f5](https://github.com/scmccart/looah/commit/0dd22f55398338ea2d042e938be5607cb3c8a9cb))
* **runtime:** compile hot functions to .NET code while they run, with Looah.IlTier ([#63](https://github.com/scmccart/looah/issues/63)) ([dc6798b](https://github.com/scmccart/looah/commit/dc6798bb8387c8745b46b03655257edc2d8d2d66))
* **runtime:** pass the official Lua 5.1 suite and bound what scripts can use ([#45](https://github.com/scmccart/looah/issues/45)) ([6a2da4a](https://github.com/scmccart/looah/commit/6a2da4a904d40b5e975606b093be385c684fa6a1))
* **runtime:** run __gc finalizers of userdata on the engine's thread ([#60](https://github.com/scmccart/looah/issues/60)) ([6a050e4](https://github.com/scmccart/looah/commit/6a050e4743423f06489de16aadc09ea654254f6f))
* **runtime:** run compiled code under an instruction budget (count hook) ([#65](https://github.com/scmccart/looah/issues/65)) ([5ad95cc](https://github.com/scmccart/looah/commit/5ad95ccc2fc5f420330dbe522892d886024df81e))
* **runtime:** run scripts and share globals in one call, a time limit, final disposal ([#77](https://github.com/scmccart/looah/issues/77)) ([1d086ba](https://github.com/scmccart/looah/commit/1d086ba6674fe463be7196269d92f71676aeeaed))
* **stdlib:** add debug, package and loadfile libraries, the frame API and per-thread hooks ([#42](https://github.com/scmccart/looah/issues/42)) ([3316e6f](https://github.com/scmccart/looah/commit/3316e6f0313c44263f0212edc230928facb5e426))
* **stdlib:** add LuaJIT 2.1 extensions: goto, bit, new escapes and library additions ([#43](https://github.com/scmccart/looah/issues/43)) ([75948b3](https://github.com/scmccart/looah/commit/75948b379abd62c45b5f043b56caf814169f9de1))
* **stdlib:** add the base library, conformance corpus and sandbox checks ([#34](https://github.com/scmccart/looah/issues/34)) ([b14d676](https://github.com/scmccart/looah/commit/b14d67667cdb52e95f77854aecf3cb111a9c8edd))
* **stdlib:** add the io and os libraries over host ports ([#40](https://github.com/scmccart/looah/issues/40)) ([ec12eb5](https://github.com/scmccart/looah/commit/ec12eb56bd2319bda34475058f5d3a1e1aa32e1b))
* **stdlib:** add the string library, with bounded patterns and string.format ([#38](https://github.com/scmccart/looah/issues/38)) ([2e3936d](https://github.com/scmccart/looah/commit/2e3936d7097cc1400e1f038c1410930be7c03f62))
* **stdlib:** add the table and math libraries, with a seeded engine generator ([#39](https://github.com/scmccart/looah/issues/39)) ([c0009ea](https://github.com/scmccart/looah/commit/c0009eaab7e53d33e38d38a58f68604420d43ea4))
* **vm:** add the interpreter, engine API, calls, metamethods and Lua errors ([#33](https://github.com/scmccart/looah/issues/33)) ([f911f1e](https://github.com/scmccart/looah/commit/f911f1e0e30096a0d32295440d523b40bc40d196))


### Bug Fixes

* **interop:** count what scripts give to host objects against the memory limit ([#53](https://github.com/scmccart/looah/issues/53)) ([d36c361](https://github.com/scmccart/looah/commit/d36c36180116dd92e4d5c749a1166562405c9920))
* **parser:** reject too-deep nesting when the stack runs low instead of crashing ([#35](https://github.com/scmccart/looah/issues/35)) ([fac0f38](https://github.com/scmccart/looah/commit/fac0f38e054a979253fc8e6dbca927fe038d2c81))
* **runtime:** a job's task fails with the exception that stopped the job ([#78](https://github.com/scmccart/looah/issues/78)) ([41bc180](https://github.com/scmccart/looah/commit/41bc180e46a225e010f8fab2fb84117a25518f24))
* **runtime:** starting a job charges what it takes against the memory limit ([#83](https://github.com/scmccart/looah/issues/83)) ([fc3bb4f](https://github.com/scmccart/looah/commit/fc3bb4f6b9c740a823deca0e625674efeaba3432))
* **stdlib:** table.insert and remove are bounded and lose nothing in tables with holes ([#79](https://github.com/scmccart/looah/issues/79)) ([d4977aa](https://github.com/scmccart/looah/commit/d4977aa0ac641429334d1be68e74cec9ceaca5d6))
* **tests:** turn off concurrent GC in test hosts so allocation tests are exact ([#41](https://github.com/scmccart/looah/issues/41)) ([0b7aece](https://github.com/scmccart/looah/commit/0b7aece7acdefd946e10ac31a47a51c7f67d97e8))


### Performance

* **runtime:** avoid store-forwarding stalls in strings, number text, the lexer and resumes ([#46](https://github.com/scmccart/looah/issues/46)) ([eb9bd3b](https://github.com/scmccart/looah/commit/eb9bd3b991a66172079e192bebdaf45647b89562))
* **runtime:** faster fields, globals, calls and pcall in compiled code ([#64](https://github.com/scmccart/looah/issues/64)) ([4065000](https://github.com/scmccart/looah/commit/406500078f264bc3598f3a5728a448979be39962))
* **runtime:** raise caught errors without a .NET exception ([#47](https://github.com/scmccart/looah/issues/47)) ([2efecd3](https://github.com/scmccart/looah/commit/2efecd32a9da1a00cfd04adac4ba81607b1c3871))


### Refactoring

* **runtime:** settle the public API before the first release ([#76](https://github.com/scmccart/looah/issues/76)) ([130e09f](https://github.com/scmccart/looah/commit/130e09f188bb992dd4d248328abd1d586df80e0f))
