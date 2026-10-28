# Pilot BCF Exchange 1.2.2

- Fixed incomplete BIM-object linkage during BCF -> Pilot import.
- Import resolver now stores the exact `IModelElement.Version` for the matched IFC object.
- Import writes both `bimObjectId` and `bimObjectVersion` together.
- If a model element version cannot be resolved, the importer deliberately creates the issue unlinked rather than writing a partial link that can crash the Pilot-BIM renderer.
- The `placement` attribute is intentionally not synthesized in this build: BCF component selection identifies the object but does not provide Pilot's native point-placement payload.
- Stable 1.1 export/snapshot behavior is unchanged.
- Author metadata: kartashov_ma.
