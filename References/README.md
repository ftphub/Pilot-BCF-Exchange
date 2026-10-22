# Vendor references — do not commit binaries

For local Windows compilation, place these DLLs from a compatible, legally obtained **official Pilot SDK** into this folder:

- `Ascon.Pilot.SDK.dll`
- `Ascon.Pilot.Bim.SDK.dll`

They are referenced by `..\PilotBcfExchange.csproj` with `<Private>False</Private>`. **Do not upload them to GitHub or include them in a release** without verifying vendor redistribution rights. Do not mix versions from unrelated SDK bundles.

SDK documentation: https://pilot.ascon.ru/docssdk/
