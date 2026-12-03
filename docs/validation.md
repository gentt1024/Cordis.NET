# Validation

English | [中文](validation.zh.md)

## Choose the check

- **Documentation changes:** run `python scripts/check-docs.py`.
- **C# formatting:** run `python scripts/format.py --check`.
- **Focused code changes:** run the owning unit/integration test suite (see [development](development.md#fast-loop)).
- **Runtime, packaging, compatibility, or release changes:** run `python scripts/verify.py` (and `python scripts/verify-authoring.py` for authoring/package consumers).

Keep required CI checks green; local supplements do not turn a failed complete gate into a passing run, and different candidates cannot be combined into one acceptance result.

## Current release and source

- **Latest published release (`0.2.2-alpha.1`):** The [release page](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.2-alpha.1) identifies the tag, formal workflow, manifest, and checksums for the published `net10.0` preview.
- **Current source / `0.2.2-alpha.2` release candidate (pending formal tag publication):** Frozen on `main` (`0c36dca`) on `.NET 11` (`SDK 11.0.100`, single `net11.0`, C# 14) against the same [upstream lock](../upstream.lock.json) (DSH `0.2.2-rc.5` / `9c2670d`, Cordis `4.1.0`). Both `.NET 11` migration ([PR #43](https://github.com/gentt1024/Cordis.NET/pull/43)) and linked `Complete` watching + `Failed` Fiber alignment ([PR #44](https://github.com/gentt1024/Cordis.NET/pull/44)) passed Windows/Linux CI and physical Mac same-batch consumption, and an independent downstream consumer verified ordinary `dotnet build` auto-adoption, `Failed` Fiber single-apply preservation, and healthy `Complete` recovery in a long-lived Host. Formal `0.2.2-alpha.2` publication still requires a passing `v0.2.2-alpha.2` tag release run and a new tag-bound physical Mac receipt before `nuget-production` approval; candidate runs do not substitute for tag release evidence.

Core and upgrade differential traces compare directly with output from `9c2670d3bce5275e0d1610272958121af87787bb`. Windows original-source tests record a separate verification patch identity. The real-browser consumer changes a client module source through the running profile Loader and checks publication, unchanged content, and HTTP responses after withdrawal of the last source.

In PR and release workflows, portable consumers start once Linux runtime validation succeeds and uploads its verified batch. They check the producer receipt against the checkout, run, and attempt, plus package, runtime, and author-tool hashes. Windows runtime validation runs independently. Both required PR checks and the release sealing job wait for both runtimes, upstream source checks, and all scheduled portable consumers to pass.

In the regular Linux CI run, the portable job owns the CLR deployment, multi-entry, Typert, and Remote package consumers on the downloaded Linux batch (including Typert Native AOT callers). The producer still exercises package contents, symbols, independent HTTP consumers, and JIT/AOT before recording batch hashes. Windows validates its own packages as well as the downloaded Linux batch. Local package verification and tagged releases run the full producer suite.

Keep new package checks on the producer by default. Move a check into `consume_portable_packages` in `scripts/verify.py` only after confirming that `scripts/verify-portable-authoring.py` runs the same script on the downloaded Linux batch with equivalent inputs, RID, and AOT options.

## Physical macOS acceptance

For a platform or authoring candidate, the maintainer accepts the candidate after a physical Mac has consumed the verified Linux batch. For a release, the maintainer requires a new receipt from the **release tag and its release run** before approving `nuget-production`. A missing or failed Mac result holds that approval. Windows and Linux continue to run in GitHub Actions. Record the Mac result separately from hosted job conclusions.

1. Check out the producer's actual commit on case-sensitive APFS. Use the SDK from `global.json`, the Node and Python versions from `portable-authoring.yml`, and real Chrome. Put the checkout, verification output and temporary files on the case-sensitive volume.
2. Download the original package batch and `portable-authoring-inputs` from the same Linux run and attempt. Verify each downloaded ZIP against its GitHub SHA-256 before extracting it. Set `GITHUB_RUN_ID` and `GITHUB_RUN_ATTEMPT` to the producer values so the script checks the producer receipt. From the checkout run:

   ```sh
   npm ci --prefix clients/modules --ignore-scripts
   python3 scripts/verify-portable-authoring.py --packages "$packages" --inputs "$inputs" --output "$new_output"
   ```

   The two input paths are the extracted directories. The output directory must be new. On Mac the command uses JIT and headless Chrome. Native AOT and the Windows/Linux CLR deployment checks have separate coverage.
3. Verify `results.json` reports `requested-checks-passed` and all requested steps exited zero. Record the checkout/tree, run/attempt/job, package version, both artifact IDs and ZIP digests, tool digest, environment, step and browser outcomes, and digests of the original results and evidence index. Keep those originals in maintainer-accessible storage beyond Actions retention. Link the sanitized receipt from the candidate review and include the tag-specific receipt with public release evidence. The [PR #43 receipt](../verification/net11-authoring-2026-12-03/macos-portable.json) gives a concrete example.

## Current U1 verification scope

The current behavior baseline is DSH `0.2.2-rc.5` at `9c2670d3bce5275e0d1610272958121af87787bb`. The original upstream tests run on the recorded derived tree `f4f0f3f8bb6dfb5aebf7767f4a1550a0401d8fc6` (from [candidate-adaptation.json](../reference/candidate-adaptation.json)); Core/Loader originals come from `0b96d9fd517b998e44e2209560c9e5f0671ce933`. The [execution manifest](../reference/candidate-manifest.json) and [file counts](../reference/candidate-suite-counts.json) identify the selected source-suite scope. Original execution and native differential results have separate receipts.

Passing upstream source cases establishes source execution; passing a native consumer establishes that consumer's contract. Neither alone proves complete one-to-one assertion equivalence; `Implemented`, `Executed`, and `Assertion reviewed` retain their separate [compatibility meanings](compatibility.md#status-vocabulary). The immutable [historical inventory](upstream-tests.json) and [candidate delta review](candidate-delta-review.json) remain preserved separately.

Configuration differential traces compare `0.2.2-rc.5` directly (including C15 pending/direct/Loader volatile updates, C23 inserted subtree ownership, and C25 activation-owned update hooks). Core lifecycle and configuration access acceptance checks live in [Core behavior tests](../tests/Cordis.Core.Tests/UpstreamTests.cs) and [scenario-map.json](scenario-map.json). For the historical `0.2.1-rc.2` `C01–C22` coverage index and S10 promotion boundary, see [0.2.1-rc.2-candidate-coverage.md](archive/0.2.1-rc.2-candidate-coverage.md).

## Released version evidence

- **[0.2.2-alpha.1](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.2-alpha.1):** Published `net10.0` preview (SDK `10.0.114`) adopting DSH `0.2.2-rc.5` / Cordis `4.1.0` at tag commit `0239a4750ce128cca1df3629cbaf398417e7d6c5`; validated Windows x64 and Linux x64 (including `.NET 10` and `.NET 11` portable CLR consumption).
- **[0.2.1-alpha.4](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.1-alpha.4):** Release validation required Windows and Linux consumption of the same Linux-produced packages, browser runtime, and author tools; macOS authoring/browser validation was deferred for that release.
- **[0.2.1-alpha.2](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.1-alpha.2):** Passed all 18 jobs in [formal run 41412379531](https://github.com/gentt1024/Cordis.NET/actions/runs/41412379531) at tag commit `4da57d783d77f31ee94839fce099183a06ad3367`.
- **[0.2.1-alpha.1](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.1-alpha.1):** Published 2026-10-27; passed all 18 jobs in [formal run 40428314986](https://github.com/gentt1024/Cordis.NET/actions/runs/40428314986) at tag commit `a2728c7e929a01a586fc714d9b397eaf9549e153` on fixed DSH `687f282e8625c6b8d11ff58211a90524be2e4317`.
- **[0.2.0-alpha.5.2](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.0-alpha.5.2):** Passed its [seven-job formal run](https://github.com/gentt1024/Cordis.NET/actions/runs/39145687915).

Earlier release evidence remains attached to its respective tag and does not validate later source changes.

## Accepted risks and evidence boundaries

- **Cold Jint startup latency:** Cold Jint construction and native initialization can delay HMR refresh, queued work, and draining shutdown. Historical timeouts remain recorded failures, and passing CI does not establish a product latency bound. The HMR reconciliation regression allows up to 30 seconds per refresh (including first Jint use) while still requiring error publication, retained state, recovery, and cleanup.
- **Platform and IDE scope:**
  - **Current `.NET 11` (`0.2.2-alpha.2`) acceptance:** Windows x64 and Linux x64 run in GitHub Actions (runtime, upstream source shards, package/AOT, and same-batch portable CLR consumption). macOS runs on a physical Mac on case-sensitive APFS consuming the exact same Linux batch with JIT and headless Chrome (not full runtime, application, or Native AOT acceptance); formal releases require a new tag-bound physical Mac receipt before `nuget-production` approval.
  - **Original U1 (`0.2.2-rc.5` / `0.2.2-alpha.1`) integration acceptance:** Covered Windows x64 and Linux x64 (runtime, upstream source shards, package/AOT, and `.NET 10` / `.NET 11` portable CLR consumption); macOS was not part of that U1 pass.
  - **Historical macOS evidence:** Earlier published releases (`0.2.0-alpha.5.2`, `0.2.1-alpha.1`, `0.2.1-alpha.2`) included same-batch macOS authoring/browser consumer checks only (not full runtime, application, or AOT acceptance); `0.2.1-alpha.4` deferred macOS validation.
  - **IDE and UI boundaries:** Rider acceptance does not cover other IDEs. Windows document opening proves system handoff, not editor contents or other desktop platforms. WPF, Avalonia, Godot .NET, and Blazor remain named consumer integrations requiring their own evidence (see [remaining support boundaries](development.md#remaining-support-boundaries)).
- **Author-directory protection:** Prevents accidental output/input overlap, not hostile concurrent filesystem modification.

## Historical evidence

- [.NET 11 migration and explicit linked-author experiment](archive/net11-linked-authoring.md)

- **Pre-promotion S1–S10 validation logs (`2026-10`):** [archive/2026-10-validation-log.md](archive/2026-10-validation-log.md)
- **Historical `0.2.1-rc.2` capability coverage (`C01–C22`):** [archive/0.2.1-rc.2-candidate-coverage.md](archive/0.2.1-rc.2-candidate-coverage.md)
- **Original pre-alpha5 validation record:** [1ed99e39/docs/validation.md](https://github.com/gentt1024/Cordis.NET/blob/1ed99e39c44c8f7ecbd064b365b8ebb31530f3c4/docs/validation.md)
- **Tracked machine-readable receipts:** [verification](../verification) (Git does not preserve untracked packages, TRX files, screenshots, or expired CI artifacts).
