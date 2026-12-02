# Updating the locked behavior target

1. Check out a candidate DeepSeek Harness commit separately. Preserve all existing checkouts.
2. Compare the full `vendor/README.md`, package manifests, each vendored source tree, boot HMR,
   app-boot, plugin-manager composition behavior and package-manifest types. Review every local
   modification, including new entries at the end of the log.
3. Find the actual source-origin commits and original tests; do not substitute npm latest.
4. Run `python scripts/verify_candidate_upstream.py discover` on both pinned checkouts, then
   `node reference/inventory-candidate.mjs` on that inventory. The [source workflow](../.github/workflows/upstream.yml) shows the exact arguments. Review
   removed/added/parameterized tests and reconcile stable IDs with port mappings. A source
   probe is not an original-test adaptation. Keep gaps explicit.
5. Update the reference loader's commit assertion and source excerpts only with a reviewed
   baseline update. Reference code must still execute the original algorithms. Re-run ordered
   differential traces before modifying C# expectations.
6. Change C# behavior and regressions, update the public API snapshot only when intentional,
   and execute JIT, native AOT, CLR replacement and isolated NuGet consumption.
7. Commit lock, source, mappings and evidence together. Record platform limits. Generate the
   source ZIP with `python scripts/source-archive.py`; it requires a clean committed tree and
   validates extracted paths, project references and every tracked file's SHA-256.

The 0.2.2-rc.5 promotion uses the reviewed source assembly in
`reference/candidate-adaptation.json`. `harness.commit` is the real upstream
commit; `harness.sourceAdaptation` selects its exact local patch. The derived
commit is reconstructed, never fetched as an upstream ref. Current CI and
release share the discovery/shard/union workflow. Preserve the original
commit object, old source inventory and dated failures when preparing a later
baseline; do not relabel them as new validation.
