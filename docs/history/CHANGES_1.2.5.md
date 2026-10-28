# Pilot BCF Exchange 1.2.5

Base: stable 1.2.4.1.

Changes:
- preserves the proven 1.2.4.1 import/export path as fallback;
- fixes imported BIM object version to Pilot local time;
- calculates native Pilot remark placement as a surface touch-point offset relative to the primary mesh center;
- uses camera-ray / primary-mesh triangle intersection after FitToView;
- if native marker calculation fails, automatically falls back to 1.2.4.1 placement behavior;
- adds `Очистить некорректные` for explicitly selected incomplete linked remarks (missing placement and/or bim_viewPoint);
- cleanup uses IObjectModifier/DeleteById and requires confirmation;
- export behavior remains unchanged from the stable branch.

Developer: kartashov_ma
