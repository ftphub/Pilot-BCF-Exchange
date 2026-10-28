# Pilot BCF Exchange 1.2.3 Diagnostic

- Adds **Диагностика выбранных** to the export window.
- Dumps raw Pilot IDataObject fields and attributes for selected remarks and their child objects (including bim_viewPoint).
- Intended to compare a native editable Pilot remark with a BCF-imported malformed remark before changing creation logic again.
- Does not attempt another guess at `placement`; stable export path remains unchanged.
- Developed by kartashov_ma.
