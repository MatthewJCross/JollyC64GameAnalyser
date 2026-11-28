# Phase 73.100 — Extended discovery

Default native analysis: 50 million instructions; accepted range 1–100 million. Joystick exploration defaults on, with an initial neutral period and longer input holds. Compatibility exploration is unchanged. Additional observed foreground roots are bounded to 128; existing evidence and linking guards remain. Generated live execution logs the failing PC and last 128 continuation addresses to NativeExecutionErrors.log beside the executable when writable. WaveOut no longer sets DesiredLatency.

Reanalyse Beamrider and regenerate. Check whether $80EA is linked and whether 500 continuous intervals still pass. Longer exploration may expose additional unsupported code or change the retained validation window; it does not prove complete gameplay coverage. No CPU interpreter fallback.
