# Weak chains: results

**Question:** can a script hang the host with weak tables whose values lead to other keys?

**Answer:** yes, with dependent handles, so looah has none. D-081 in the [decision log](../../docs/spikes/decision-log.md) has the decision, the
alternatives and the measurements.

The probes ran one script or one shape of .NET handles in a process of its own, with a heap limit and a timeout, and timed one
full collection. In short:

| Case | Dependent handles | Weak handles only |
| --- | ---: | ---: |
| A chain of 10,000 entries (`hold[k] = n; k = n`) | 15 s | |
| A chain of 4,000 | about 1,600 ms | 0.2 ms |
| A chain of 200,000 | | 10 ms |

The code was removed once the product had replaced it, and is in history at 1d086ba. What guards the answer now is
`WeakSweepTests`, `UpvalueIdsTests` and the conformance scripts in `tables/weak-chains`.
