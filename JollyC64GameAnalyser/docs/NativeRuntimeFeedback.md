# Native runtime feedback (73.107–73.115 development pass)

Generated games now capture a paired JSON and 64 KiB RAM file in NativeFailureEvidence on execution failure. The JSON contains the last dispatched register state, current hardware and stack state, clock, recent addresses and RAM SHA-256. Only unlinked dispatch failures are marked BeforeInstruction; other failures may contain partial instruction effects and must not be resumed as exact checkpoints. Import/replay is not implemented yet.

Discovery retries missing static successors after page evidence has accumulated, with four bounded passes and up to 256 additional candidates. Extended exploration alternates joystick ports independently and together. Existing stability and code-write guards remain in place.

Test Beamrider at 50 million instructions, inspect missing continuation edges and verify the intro, start, movement, firing and sector progression. On failure retain the paired evidence files and conversion report. No XAML changes. Full collision modelling, self-modifying code, multiple indirect targets and multi-scenario validation remain outstanding.
