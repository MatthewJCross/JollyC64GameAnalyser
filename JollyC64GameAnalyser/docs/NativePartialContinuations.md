# Independent native continuations (73.101–73.106, partial implementation)

Whole-routine linking remains unchanged. Timed batches additionally compile individual supported instructions from unresolved candidates into statically generated C# continuations. These are not interpreted opcodes. The continuation table reports missing direct edges and exposes actual compiled addresses to validation. Dynamic returns still require runtime coverage.

TXS/TSX and physical pushes/pops are supported in independent continuations. VIC collision reads use the existing hardware read/clear semantics; this does not implement missing collision generation. Indexed ordinary RAM stores in independent continuations check the effective address against protected code and active mapping. Direct code writes remain rejected. No discovery trust restrictions have been relaxed; recursive discovery and multi-scenario validation remain outstanding.

Apply over 73.100. Reanalyse and export Beamrider at 50 million instructions. Check Independent continuation addresses added, Missing continuation edge, continuous validation and runtime log. Do not bypass validation. The previous WaveOut fix remains in place.

Source checks and ZIP integrity only; .NET/Windows runtime unavailable in the build environment.
