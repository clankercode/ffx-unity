land with follow-ups
reviewed head f50868776 (code a01afc23d), lead review (small text-only lane, MiniMax flash)

- ShellHeader.Crumbs picks the home crumb in one place: HomeLong "FFX|Unity" when no level follows, HomeShort "FFX|U"
  otherwise; callers only drop the old first argument; link counts unchanged. Ui.Text assigns only on change, the
  names are constants: no per-frame allocation.
- Test EscShellTests.TheHomeCrumbIsTheLongFormAloneAndTheShortFormWithMoreCrumbs covers root, Settings > Graphics and
  the click back home. Lane ran compile ok + 119/119 + check-test-filter ok.
- Pictures looked at by the lead (x-boss esc-shell self-test, 1920x1080): home "FFX|Unity" (Remastered and Classic),
  "FFX|U > Settings > Display" further in; no clipping or wrap; 0 layout faults in the run.

Follow-ups:
1. The setup screen's wordmark (SetupFlow) shows FFX|Unity but no picture was taken: check it in a build.
