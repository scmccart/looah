# Hash flooding: results

**Question** (add-official-test-suite D7): what bounds the work a script can cause with keys crafted to collide, while traversal order stays the same for engines created with the same options?

**Answer:** bound every chain, and when a table would pass the bound, keep its entries in insertion order and find them through a hash keyed by .NET's per-process secret. The secret never decides an order, so nothing a script sees depends on it. One more multiply in the string hash keeps honest tables far from the bound.

**Status:** the growth rates, the counts and the tests below are final. The times are single runs on a busy machine (load average 6 to 31): read them as orders of magnitude. The full-job benchmarks haven't been run.

Machine: AMD Ryzen 7 8745HS, Linux 7.0, .NET SDK 10.0.405. Base commit 6bcd705. The code was removed once the product had replaced it, and is in history at 1d086ba.

## The attack

Every hash structure a script can fill was open, except those on .NET's `Dictionary<string, ...>`, which switches to a keyed hash by itself after many collisions (known from .NET, not measured here).

| Structure | Can collisions be built? | Cost to the attacker | Effect |
| --- | --- | --- | --- |
| String keys in nodes | Yes, for one 32-bit hash | One line of Lua (below) | Quadratic |
| Number keys in nodes | Yes: 2^20 whole numbers or doubles with one hash | `2^52 + i * (2^32 + 1)` | Quadratic |
| `next` and `pairs` | They look the last key up at each step | As above | Quadratic traversal |
| Weak tables | Yes, and keys need only be *near* each other, since probing is linear | 16 objects made per object kept, picked by `pairs`' order in an ordinary table | Quadratic |
| Shape transitions at the root | Yes, up to the 4,096-shape cap | 4,000 record types | Up to 4,000 comparisons per new record |
| String cache, recent part | Yes | | Harmless: a new string replaces the old one |
| String cache, pinned part | Yes, by loading a chunk of constants | One `loadstring` | **Every** new short string in the engine slows down, other mods' included |
| Front end: names, string and number constants | Yes (FNV-1a, and `double.GetHashCode`) | A short birthday search, or none for numbers | Quadratic compile inside `load`, where no hook runs |
| `debug.upvalueid`'s map | In principle: the low bits of .NET's identity hashes repeat (low 8 bits every 16,384 objects) | Needs `debug` | Quadratic. Not demonstrated |
| Objects as keys in nodes | About n² objects made for a chain of n | Too dear to matter much | Bounded by the same defence |
| Labels, module names, memory file system | `Dictionary<string, ...>` | | Defended by .NET |

**No seed helps the present string hash.** Flipping the top bit of one 8-byte word, and two bits of the next, leaves the state unchanged for every start value. So `"aaaaaaaaaaaaaaaa"` and `"aaaaaaa\225aaaaeaa\225"` are interchangeable anywhere in a string, and 17 such blocks give 131,072 strings with one hash.

`run.sh 6000 100 attack <variant> <script> 100000`, 10^5 keys, insert and look up (except `next`: traverse, and `first-keys`: make records), in ms:

| Script | Now | Prototype | Prototype, honest keys |
| --- | ---: | ---: | ---: |
| strings | 91,432 | 59 | 52 |
| doubles | 14,929 | 41 | 41 |
| weak-numbers | 35,369 | 51 | 46 |
| weak-objects | 9,309 | 68 | 64 |
| next | 7,115 | 27 | 22 |
| first-keys | 726 | 107 | 26 |

40,000 colliding items in one chunk, compile time in ms:

| | Now | Prototype | Now, honest |
| --- | ---: | ---: | ---: |
| names | 12,719 | 205 | 241 |
| strings | 7,945 | 125 | 146 |
| numbers | 4,355 | 88 | 82 |

Another script making 200,000 short strings after a chunk with 80,000 crafted constants was loaded: 87 ms without the attack, 2,071 ms with it, 92 ms on the prototype.

## The approaches

Keys compared per key, 20,000 keys (4,096 where SipHash collisions had to be searched for), `run.sh 3000 100 candidates 20000`:

| Approach | Attack | Insert | Look up | Defeated by |
| --- | --- | ---: | ---: | --- |
| Now | random keys | 1.3 | 1.3 | |
| Now | crafted | 9,999.5 | 10,000.5 | anyone |
| (a) reseed this hash | crafted for the fixed seed | 1.4 | 1.3 | |
| (a) reseed this hash | any-seed keys | 9,999.6 | 10,000.5 | any-seed keys, even with a secret seed |
| (a) SipHash, seed from the options | adaptive | 2,015.9 | 1,014.8 | a search |
| (b) host seed, this hash | any-seed keys | 9,999.5 | 10,000.5 | any-seed keys, even with a secret seed |
| (c) SipHash-1-3, seed secret | crafted | 1.3 | 1.3 | |
| (c) SipHash-1-3, seed known | searched | 2,047.5 | 2,048.5 | a search |
| (d) error at the cap | crafted | 0.1 | - | nobody, but see below |
| (e) balanced tree | any | 45.5 | 13.6 | nobody |
| (f) insertion order and a keyed hash | any, adaptive included | 0.8 | 1.3 | nobody without the process's secret |

**The search for a known seed** tries 2^17 strings per key for a table of 10^5: 26 million took 0.2 s on one thread, so 10^5 keys take about 100 s, once, offline. An option that fixes order for replays is by nature known.

| | (a) seed | (b) | (c) | (d) error | (e) tree | (f) chosen |
| --- | --- | --- | --- | --- | --- | --- |
| Order of honest tables | same | changes with the seed | changes with the seed | same | same | same |
| Order of an attacked table | depends on the seed | as above | as above | none: an error | the same everywhere | the same everywhere: insertion order |
| `next` across the change | only an insert changes it, as for any rehash | no change | no change | no change | as (a) | as (a) |
| Cached string hashes and shapes | a second hash | all change | all change, dearer per string | same | same | a second hash, cached in the string's padding |
| Allocation, honest | none | none | none | none | none | none |
| Allocation, attacked | none | none | none | none | 12 B a node | 4 B a node |
| Cost of a false alarm | another order | - | - | **an honest script fails** | slower, same results | another order |
| Extra code | small | small | small, on every string | least | about 100 lines | about 80 lines |

(e) needs no secret and is a sound second choice. It compares 10 times as many keys, and each comparison of two long strings can read both.

(d) is ruled out by measurement: honest tables pass any useful cap (next section).

## The threshold: 32

The longest chain honest keys make in a full node array (`run.sh 2000 200 chains`):

- **Whole test suites and bench scripts:** the longest chain was 7 keys, over 0.7 million colliding inserts (conformance with the official suite, StdLib and Runtime tests, and `ScriptBenchmarks`' scripts).
- **Most key sets** (dictionary words, paths, hex ids, fractions, timestamps, random bytes): 5 to 14 at up to 2 million keys.
- **Numbered names** (`"key" .. i`): up to 32. Over 600 prefixes and 13 sizes, 677 of 7,800 tables passed 16 and none passed 32. The mean lookup compared up to 7.5 keys where a good hash compares 1.5.
- **Packed coordinates, `x * 2^32 + y`:** 14 at 8,192 keys, 111 at 65,536 and 743 at 2 million. The number hash folds the two halves together, so this honest table is a flood by itself. (f) makes it fast.

So the string hash is weak for the commonest honest names. **One more multiply** (`(uint)hash * Multiplier >> 32`) brings the longest chain over those 7,800 tables from 32 to 10 and the mean lookup from 1.94 comparisons to 1.50. It is part of the recommendation, not a nicety: with it, 32 is three times the longest honest string chain. Without it, the bounded string cache would also lose honest constants (75 of 200 for `"entity_name_" .. i`; none with it).

## A cap on insertion isn't enough

Checking the chain's length when a key is inserted doesn't bound lookups. An insert may take over a dead node in its main position, and that node may be in the middle of another chain. The two chains join, each still short from its own start, and a script can string together as many as it likes: 4,051 nodes in a table of 4,096, with no insert seeing more than 31. `PrototypeTests.Chains_cannot_be_strung_together_through_dead_nodes` fails that way if the fix is removed.

**The fix:** a dead node leaves its old chain before it is reused. No key is placed differently, so honest order doesn't change (300 random histories of 2,000 writes match the product's order exactly). Lookups then need no counter: every chain is bounded when it grows.

## Checked

- `tests/`: 19 tests, all passing: the generator, the model, the bound on every structure, order in two processes.
- The product's own 3,011 tests on the prototype (`overlay.sh`), warnings as errors, both target frameworks: no failure. With the extra multiply, six fail: the five `Hashes_are_the_same_in_every_process` cases and `Traversal_order_is_the_same_in_every_run`, which pin the old hash's values.
- Every benchmark runs (`--job dry`), and the three variants give the same result for every script.

## Not measured

- Every time that decides something: `bench --filter '*TableBenchmarks*' '*ScriptBenchmarks*' '*AttackBenchmarks*' '*CandidateBenchmarks*' '*HashBenchmarks*' '*CompileBenchmarks*'` on a quiet machine. The extra branch in a node lookup, the walk when an insert collides, weak tables' new layout and the extra multiply are the costs to look for.
- NativeAOT: the harness has not run the prototype. The prototype gets its keyed hash from `string.GetHashCode`, whose documentation says only that hashes may differ between runs. `Attacked_tables_have_the_same_order_in_every_process` checks that they do on the JIT; the product needs the same check under NativeAOT.
- `debug.upvalueid`'s attack.

## Not a collision, but found on the way

A table with one free node rehashes on almost every insert that follows a removal (`scripts/thrash.lua`): 65,535 live keys, one removed and one added, about 3 ms per insert, growing with the table. PUC-Rio 5.1.5 takes 1.3 ms. No hash is attacked, so this defence doesn't touch it.
