# Pilot BCF Exchange 1.2

Author: kartashov_ma

## New

- First BCF 2.1 -> Pilot-BIM import workflow.
- New `Импортировать BCF` button in the main BCF window.
- Preview table before import with BCF title/type/status, IFC GUID and Pilot object match result.
- IFC GUID -> Pilot internal BIM element GUID conversion and verification through `IModelStorage`.
- Imported topics are created as standard `bim_modelIssue` objects in the remarks folder of the matching model part.
- Imported BCF comments are copied to the Pilot object chat with original BCF author/date included in the text.
- BCF `AssignedTo` and `TopicStatus` are mapped when an unambiguous Pilot person/state is found.
- Topics whose IFC object is not found can still be imported unlinked after explicit confirmation.
- UI and assembly metadata now credit `kartashov_ma`.

## Deliberate limits of 1.2

- Import creates new Pilot issues only; duplicate/update synchronization is planned for a later version.
- All imported BCF topic types are safely mapped to `bim_modelIssue`; project-specific Pilot remark types can have mandatory custom fields.
- BCF camera/snapshot is not yet converted into a native `bim_viewPoint` on import.
- Original BCF comment authors cannot be impersonated through Pilot API; imported messages are sent by the current Pilot user and preserve original author/date in the message text.
