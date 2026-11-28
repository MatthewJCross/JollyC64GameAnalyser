# 73.117 — Low absolute indexed operands

Beamrider failure evidence at A436 contains D9 1B 00 (CMP $001B,Y). The following stores at A43B, A443 and A449 use the same absolute indexed addressing mode. Unlike zero-page indexed addressing, the effective address does not wrap at 255.

Timed reads now resolve the full effective address through the existing RAM mapping guard. Independent continuation stores use the existing shared executable-code protection and write mapping guard. Whole-routine low absolute indexed writes and read-modify-write destinations remain conservatively excluded. Stack-page accesses remain explicitly unsupported by the existing mapping guard.

No game-specific addresses are added. Runtime evidence import is not implemented in this patch. Rebuild and regenerate; inspect continuation coverage and continuous validation before gameplay testing.
