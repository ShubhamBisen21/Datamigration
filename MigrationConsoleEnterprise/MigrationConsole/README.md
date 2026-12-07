# MigrationConsole Enterprise

.NET Framework 4.7.2 console migration engine for Oracle BLOB -> OCI Object Storage + DOCUMENT_STORAGE.

## Current source

SELECT ROWUNIQUE, EMPCODE, NVL(B.REVISEFLAG,'R0') CASEID,
       KEY_JDPPO, KEY_JDGPO, KEY_JDCOV,
       JD_PPO_BYTE, JD_GPO_BYTE, JD_COVRING_BYTE, ISMIGRATED
FROM PENSION_HISTORY_DATA A
INNER JOIN PENSION_HISTORY@PENSION87 B ON A.TBLROWID=B.ROWID
WHERE NVL(A.ISMIGRATED,'N') <> 'Y'

## Mapping

JD_PPO_BYTE     -> KEY_JDPPO     -> JD_PPO
JD_GPO_BYTE     -> KEY_JDGPO     -> JD_GPO
JD_COVRING_BYTE -> KEY_JDCOV      -> JD_COVERING

DOCUMENT_STORAGE receives APPLICATION_CODE=PENSION, EMPLOYEE_CODE=EMPCODE,
CASE_ID=REVISEFLAG/R0, PPO_NO=KEY_JDPPO and object metadata.

## Status

Y = every applicable BLOB uploaded/verified and DOCUMENT_STORAGE + audit succeeded.
N = one or more applicable documents failed. Failed rows are eligible for retry.

## Run

MigrationConsole.exe --table PENSION_HISTORY_DATA --max-rows 10 --dry-run
MigrationConsole.exe --table PENSION_HISTORY_DATA --max-rows 10
MigrationConsole.exe --table PENSION_HISTORY_DATA

Set OCI_PENSION_PAR_URL as environment variable or App.config appSetting.
Configure Oracle connection string in App.config.
