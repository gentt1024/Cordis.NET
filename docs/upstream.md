# Upstream baseline and provenance

English | [中文](upstream.zh.md)

The locked upstream commit is distinct from the locally assembled verification commit. `harness.sourceAdaptation` selects the [reviewed patch record](../reference/candidate-adaptation.json), which binds the upstream tree, one changed implementation file, patch digest and reproducible derived commit. Original upstream tests are unchanged. The filename retains its S10 discovery origin; the formal lock now selects this record. See [compatibility](compatibility.md) for native adaptations and [capability coverage](candidate-coverage.md) for the bounded scope.

## Locked baseline

| Role | Repository | Revision or version |
|---|---|---|
| Behavior target | `deepseek-ai/deepseek-harness` | `9c2670d3bce5275e0d1610272958121af87787bb` |
| Harness release label | DeepSeek Harness | `0.2.2-rc.5` |
| Vendored package | `@deepseek-ai/cordis` | `4.1.0` |
| Core and loader origin | `cordiverse/cordis` | `0b96d9fd517b998e44e2209560c9e5f0671ce933` |
| Group, Timer and Logger Console | `cordiverse/cordis` | `01b396240ce47cf2779c40af9bc445bb748fe112` |
| HMR | `cordiverse/cordis` | `ed8a7755c26a27a72064a21dea036ad1d1d6833c` |

The release tag points directly to the reviewed commit. Later 0.2.3 alpha tags identify different revisions. The Windows manifest-path patch derives `f4f0f3f8bb6dfb5aebf7767f4a1550a0401d8fc6` from rc.5; all platforms use that same tree.

DSH vendor change V27 accepts an explicit entry ID containing `:` while nested path lookup still splits on it. The DSH original `scripts/cordis-entry-commit.spec.ts` checks that behavior. Cordis rc.11’s original `on an id containing the separator` instead checks rejection, so that one test loads rc.11’s Loader. All other origin cases exercise the DSH vendor. Both original files run unchanged. The [native Entry commit test](../tests/Cordis.Composition.Tests/EntryCommitTests.cs) also checks that the entry is active and a nested lookup fails.

`upstream.lock.json` is authoritative. The implementation uses the DSH vendored source when it differs from an origin repository. Code behavior, source tests, and upstream documentation are separate evidence categories. The archived vendor README is retained as a [historical snapshot](reference/dsh-vendor-readme.snapshot.md), including its original local links.

## Updating the baseline

Do not float an upstream branch. Pin the target, inspect changes affecting the promised native capabilities and their necessary dependencies, add tests that expose each behavior difference, and record platform adaptations. Preserve immutable historical inventories; the whole DSH path inventory is a discovery aid, not an upgrade prerequisite. Run the native verification, relevant source comparisons, JIT/static AOT traces and isolated package consumers on Windows and actual Linux before promoting a baseline.
