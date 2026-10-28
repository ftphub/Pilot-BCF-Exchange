# Renga -> Pilot import test

Use `Renga_to_Pilot_import_test.bcf` with Pilot BCF Exchange 1.2.
It contains the filled Renga topic `Заголовок` and IFC GUID `0rqzmBU89CTOdAiLRDsfix` from the supplied test model.

Expected flow:
1. Open the matching consolidated model in Pilot-BIM.
2. BCF -> `Импортировать BCF`.
3. Select this file.
4. The preview should show `Объект найден в модели` for the topic if the same model part is loaded.
5. Create the issue and verify it appears in Pilot's remarks panel and points to the correct BIM object.
