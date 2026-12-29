## Release provenance

Proposed tag tracker-v1798583881. Windows release SHA-256 92b57ab1e089939cd23d3b9ed8dd54e7260653368242fa4c36cdf44897f23eda. Compare https://entropiaatlas.com/api/desktop/tracker . The first-party client source comes from the matching release staging files. SHA256SUMS covers the inspection tree excluding itself. Public verification parameters authenticate official updates. No signing material is provided. Independent builds have different binary hashes due to excluded artwork, compiler metadata and timestamps.

With the separately held official build inputs restored locally, recompilation matched the released executable apart from the PE timestamp and compiler-generated module GUID. No such omitted assets are distributed here.


The build packages the same client scripts and native classes. See EXCLUSIONS.md. Tests use synthetic events and compare the selected catalog with the packaged response. No official signature is created.
