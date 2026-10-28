# Pilot BCF Exchange 1.2.4.1

- Fixed CS1503 in PilotImportSceneDataService: Ascon.Pilot.Bim.SDK.Matrix4x4 is now explicitly converted to System.Numerics.Matrix4x4 before transforming mesh vertices.
- No import/export behavior changed relative to 1.2.4.
- Camera API obsolescence messages remain warnings only.
- Developer: kartashov_ma.
