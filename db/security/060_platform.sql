-- Permisos y protección del catálogo normativo del esquema plat (BLK-F1-001; 06 ENT-RegulatoryParameterSet, -Parameter, -StatutoryHoliday,
-- -AuthorityExportTemplate). El esquema está exento de RLS y de la clasificación de table-classes.json (06 §4.2): no tiene tenant. Idempotente; las tablas
-- las crea la migración de PlatformDbContext antes de db/security (06 §9.1), y sin ellas no se hace nada.
--   jornada_app_role (Api; el Worker es miembro): lee el catálogo (ILegalParameters) y escribe lo que necesita la doble aprobación de plataforma (RF-PLT-008,
--   RN-243): el alta de un set y de sus filas, y el UPDATE solo de las columnas de estado del set. Nunca UPDATE ni DELETE de una fila del catálogo.
--   Los triggers protegen la versión publicada aun frente al dueño de la base (RN-222: un resultado guarda la versión con la que se calculó) e imponen
--   la doble aprobación (RF-PLT-008 CA2, RN-243) en la base y no solo en el handler:
--     * un set publicado no cambia ni se borra (51001);
--     * un set nace como borrador limpio (con su autor, sin aprobadores ni publicación) y solo avanza por las transiciones del flujo (51003): borrador ->
--       pendiente con su primer aprobador; pendiente -> pendiente con el segundo, distinto (CK_RegulatoryParameterSet_DistinctApprovers); pendiente con
--       los dos -> publicado con su instante; borrador o pendiente -> retirado sin tocar a los aprobadores. Nunca hacia atrás (un pendiente no vuelve a
--       borrador para cambiar sus filas), nunca se cambia ni se quita un aprobador ni el autor, y el código, la descripción y la fuente no cambian fuera
--       del borrador. Ningún aprobador es el autor (UX-121; CK_RegulatoryParameterSet_AuthorIsNotApprover);
--     * sus filas solo se agregan, cambian o quitan mientras el set es borrador ('Draft') (51002).
--   La única excepción es la semilla del paquete normativo (db/seed/plat), que crea y publica su set sin autor ni aprobadores (su SUPUESTO): desactiva el
--   trigger del set solo mientras lo crea y lo publica, dentro de la transacción de las semillas. Desactivarlo exige ALTER sobre la tabla, que
--   jornada_app_role no tiene.
IF OBJECT_ID(N'plat.RegulatoryParameterSet', N'U') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON plat.RegulatoryParameterSet TO jornada_app_role;
    GRANT UPDATE (Status, FirstApprovedByUserId, SecondApprovedByUserId, PublishedAtUtc) ON plat.RegulatoryParameterSet TO jornada_app_role;
    -- El nombre anterior (antes de BLK-F1-001 parte 1b, nunca en main) solo protegía el set publicado.
    IF OBJECT_ID(N'plat.TR_RegulatoryParameterSet_Published', N'TR') IS NOT NULL
        DROP TRIGGER plat.TR_RegulatoryParameterSet_Published;
    EXEC (N'CREATE OR ALTER TRIGGER plat.TR_RegulatoryParameterSet_Workflow ON plat.RegulatoryParameterSet AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM deleted WHERE Status = ''Published'')
        THROW 51001, N''Un set publicado del catálogo no cambia ni se borra: una corrección es un set nuevo (RN-222).'', 1;

    IF NOT EXISTS (SELECT 1 FROM deleted)
    BEGIN
        IF EXISTS (SELECT 1 FROM inserted
                   WHERE Status <> ''Draft'' OR CreatedByUserId IS NULL
                      OR FirstApprovedByUserId IS NOT NULL OR SecondApprovedByUserId IS NOT NULL OR PublishedAtUtc IS NOT NULL)
            THROW 51003, N''Un set del catálogo nace como borrador con su autor, sin aprobadores ni publicación: solo la doble aprobación lo publica (RF-PLT-008, RN-243).'', 1;
        RETURN;
    END;

    -- Una fila pasa solo si la condición es verdadera: CASE deja fuera también lo desconocido (un NULL comparado), que NOT (...) dejaría pasar.
    IF EXISTS (SELECT 1 FROM inserted)
       AND EXISTS (SELECT 1
                   FROM inserted AS i
                   LEFT JOIN deleted AS d ON d.Id = i.Id
                   WHERE CASE WHEN d.Id IS NOT NULL
                        -- El autor no cambia (ni de NULL, el de la semilla, a otro).
                        AND EXISTS (SELECT i.CreatedByUserId INTERSECT SELECT d.CreatedByUserId)
                        -- Fuera del borrador, lo que se aprobó no cambia.
                        AND (d.Status = ''Draft''
                             OR (HASHBYTES(''SHA2_256'', i.Code) = HASHBYTES(''SHA2_256'', d.Code)
                                 AND HASHBYTES(''SHA2_256'', i.Description) = HASHBYTES(''SHA2_256'', d.Description)
                                 AND HASHBYTES(''SHA2_256'', i.SourceRef) = HASHBYTES(''SHA2_256'', d.SourceRef)))
                        AND (
                            -- Un borrador sigue limpio.
                            (d.Status = ''Draft'' AND i.Status = ''Draft''
                             AND i.FirstApprovedByUserId IS NULL AND i.SecondApprovedByUserId IS NULL AND i.PublishedAtUtc IS NULL)
                            -- Primera aprobación.
                            OR (d.Status = ''Draft'' AND i.Status = ''PendingSecondApproval''
                                AND i.FirstApprovedByUserId IS NOT NULL AND i.SecondApprovedByUserId IS NULL AND i.PublishedAtUtc IS NULL)
                            -- Segunda aprobación (o nada): el primero se queda y el segundo solo se agrega.
                            OR (d.Status = ''PendingSecondApproval'' AND i.Status = ''PendingSecondApproval'' AND i.PublishedAtUtc IS NULL
                                AND i.FirstApprovedByUserId = d.FirstApprovedByUserId
                                AND (d.SecondApprovedByUserId IS NULL OR i.SecondApprovedByUserId = d.SecondApprovedByUserId))
                            -- Publicación con sus dos aprobaciones, tal como se aprobaron.
                            OR (d.Status = ''PendingSecondApproval'' AND i.Status = ''Published'' AND i.PublishedAtUtc IS NOT NULL
                                AND i.FirstApprovedByUserId = d.FirstApprovedByUserId AND i.SecondApprovedByUserId = d.SecondApprovedByUserId)
                            -- Retiro (o nada, si ya estaba retirado), sin tocar a los aprobadores.
                            OR (d.Status IN (''Draft'', ''PendingSecondApproval'', ''Withdrawn'') AND i.Status = ''Withdrawn'' AND i.PublishedAtUtc IS NULL
                                AND EXISTS (SELECT i.FirstApprovedByUserId, i.SecondApprovedByUserId
                                            INTERSECT SELECT d.FirstApprovedByUserId, d.SecondApprovedByUserId)))
                        THEN 1 ELSE 0 END = 0)
        THROW 51003, N''El set del catálogo no admite ese cambio: solo avanza por la doble aprobación (borrador, pendiente, publicado o retirado) y nunca cambia a su autor ni a un aprobador (RF-PLT-008, RN-243).'', 1;
END;');
END;

IF OBJECT_ID(N'plat.RegulatoryParameter', N'U') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON plat.RegulatoryParameter TO jornada_app_role;
    EXEC (N'CREATE OR ALTER TRIGGER plat.TR_RegulatoryParameter_DraftOnly ON plat.RegulatoryParameter AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1
               FROM (SELECT ParameterSetId FROM inserted UNION ALL SELECT ParameterSetId FROM deleted) AS changed
               JOIN plat.RegulatoryParameterSet AS parameterSet ON parameterSet.Id = changed.ParameterSetId
               WHERE parameterSet.Status <> ''Draft'')
        THROW 51002, N''Las filas de un set solo cambian mientras es borrador: un set aprobado o publicado no cambia (RN-222).'', 1;
END;');
END;

IF OBJECT_ID(N'plat.StatutoryHoliday', N'U') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON plat.StatutoryHoliday TO jornada_app_role;
    EXEC (N'CREATE OR ALTER TRIGGER plat.TR_StatutoryHoliday_DraftOnly ON plat.StatutoryHoliday AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1
               FROM (SELECT ParameterSetId FROM inserted UNION ALL SELECT ParameterSetId FROM deleted) AS changed
               JOIN plat.RegulatoryParameterSet AS parameterSet ON parameterSet.Id = changed.ParameterSetId
               WHERE parameterSet.Status <> ''Draft'')
        THROW 51002, N''Los días de un set solo cambian mientras es borrador: un set aprobado o publicado no cambia (RN-222).'', 1;
END;');
END;

-- plat.AuthorityExportTemplate (06 ENT-AuthorityExportTemplate; BLK-F1-029 parte 29c): las plantillas de la exportación para la autoridad (RN-242,
--   RF-AUT-006). jornada_app_role la lee (el catálogo que ve Reporting) y escribe lo que necesitan los endpoints de plataforma (BLK-F1-029 parte 29c-2):
--   el alta de un borrador y el UPDATE solo de su estado (publicarlo). Nunca DELETE.
--   El trigger protege cada versión aun frente al dueño de la base, porque una exportación guarda la versión con la que se generó (RN-242: se puede
--   regenerar con una anterior):
--     * una versión nunca se borra: se retira (51004);
--     * nace como borrador y solo cambia su estado, de borrador a publicada o retirada y de publicada a retirada; su código, versión, definición,
--       vigencia y set no cambian nunca (51005). Una corrección es otra versión.
--   La semilla de JORNADA-PROPIA (db/seed/plat/020_authority_export_templates.sql) también la crea como borrador y la publica.
IF OBJECT_ID(N'plat.AuthorityExportTemplate', N'U') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON plat.AuthorityExportTemplate TO jornada_app_role;
    GRANT UPDATE (Status) ON plat.AuthorityExportTemplate TO jornada_app_role;
    EXEC (N'CREATE OR ALTER TRIGGER plat.TR_AuthorityExportTemplate_Lifecycle ON plat.AuthorityExportTemplate AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM deleted AS d WHERE NOT EXISTS (SELECT 1 FROM inserted AS i WHERE i.Id = d.Id))
        THROW 51004, N''Una versión de una plantilla de exportación no se borra: se retira, y una exportación conserva la versión con la que se generó (RN-242).'', 1;

    -- Una fila pasa solo si la condición es verdadera: CASE deja fuera también lo desconocido (un NULL comparado).
    IF EXISTS (SELECT 1
               FROM inserted AS i
               LEFT JOIN deleted AS d ON d.Id = i.Id
               WHERE CASE WHEN d.Id IS NULL AND i.Status = ''Draft'' THEN 1
                          WHEN d.Id IS NOT NULL
                               AND HASHBYTES(''SHA2_256'', i.Code) = HASHBYTES(''SHA2_256'', d.Code)
                               AND i.Version = d.Version
                               AND HASHBYTES(''SHA2_256'', i.DefinitionJson) = HASHBYTES(''SHA2_256'', d.DefinitionJson)
                               AND i.ValidFrom = d.ValidFrom
                               AND EXISTS (SELECT i.ValidTo INTERSECT SELECT d.ValidTo)
                               AND i.ParameterSetId = d.ParameterSetId
                               AND (i.Status = d.Status
                                    OR (d.Status = ''Draft'' AND i.Status IN (''Published'', ''Retired''))
                                    OR (d.Status = ''Published'' AND i.Status = ''Retired'')) THEN 1
                          ELSE 0 END = 0)
        THROW 51005, N''Una versión de una plantilla de exportación nace como borrador y solo cambia su estado (borrador, publicada, retirada); lo demás no cambia: una corrección es otra versión (RN-242).'', 1;
END;');
END;

-- plat.Tenant (06 ENT-Tenant; BLK-F1-002 parte 2f): las organizaciones cliente, sin datos personales de trabajadores.
--   jornada_app_role: SELECT e INSERT, lo que pide el alta asistida de POST /platform/tenants (RF-PLT-001). SUPUESTO: sin UPDATE ni DELETE mientras nada
--   cambie un tenant después del alta. Las transiciones de estado llegan con la consola de plataforma (BLK-F3-007: suspender, reactivar, extender la
--   prueba) y la baja con su job (BLK-F3-006: KekStatus, OffboardingStartedAtUtc, PurgedAtUtc), cada una con su permiso de columna. Un tenant nunca se
--   borra: su fila se retiene hasta la purga, con su constancia (06, PRV-027).
--   jornada_identity_role: solo la vista plat.TenantName (Id y DisplayName), con la que el selector de tenant de Jornada.Identity muestra el nombre de
--   cada empresa (UX-130). Ni la tabla, ni el estado, ni la KEK. SUPUESTO: 05 §4.4 solo le prevé SELECT sobre vistas mínimas de org vía procedimiento;
--   este SELECT directo sobre una vista de plat amplía esa tabla de principales hasta el PR de documentación (nota de BLK-F1-002, §11). La vista y la
--   tabla son de dbo, así que la cadena de propiedad deja leer la vista sin permiso sobre la tabla.
IF OBJECT_ID(N'plat.Tenant', N'U') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON plat.Tenant TO jornada_app_role;
    EXEC (N'CREATE OR ALTER VIEW plat.TenantName AS SELECT Id, DisplayName FROM plat.Tenant;');
    GRANT SELECT ON plat.TenantName TO jornada_identity_role;
END;

-- plat.TenantProvisioning (06 §9.3; BLK-F2-004 parte 4h-2b-3a, resolución del dueño de PA-F2-004-58): el estado durable del aprovisionamiento de cada
-- tenant, sin datos personales.
--   jornada_app_role: SELECT e INSERT, lo que pide el alta asistida (la fila pendiente nace en la transacción de plat.Tenant); el worker lo hereda para
--   leer las pendientes.
--   jornada_worker_role: además UPDATE solo de CompletedAtUtc, lo que pide el paso de aprovisionamiento (ProvisionTenantJob) para marcarlo hecho en la
--   transacción que escribe TenantCreatedV1 en el outbox. Sin DELETE: una fila nunca se borra, como su tenant.
IF OBJECT_ID(N'plat.TenantProvisioning', N'U') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON plat.TenantProvisioning TO jornada_app_role;
    GRANT UPDATE (CompletedAtUtc) ON plat.TenantProvisioning TO jornada_worker_role;
END;

-- plat.AnonymizerNetwork (05 §7.6, F12; BLK-F1-007 parte 7d): la base local de las redes de proveedores de nube, hosting, VPN y relevos, sin tenant ni
-- datos personales (es la tabla pública de ruteo de Internet).
--   jornada_app_role: SELECT, lo que lee el marcaje web (IAnonymizerNetworks) para la señal AnonymizerIp y PunchNetwork.IsAnonymizer.
--   jornada_worker_role: además DELETE e INSERT, lo que pide el job mensual (AnonymizerNetworksJob) para reemplazar todas las filas en una transacción con
--   SqlBulkCopy y CHECK_CONSTRAINTS. Sin UPDATE ni ALTER: nadie edita una fila, y la carga masiva con las restricciones activas no pide ALTER.
IF OBJECT_ID(N'plat.AnonymizerNetwork', N'U') IS NOT NULL
BEGIN
    GRANT SELECT ON plat.AnonymizerNetwork TO jornada_app_role;
    GRANT DELETE, INSERT ON plat.AnonymizerNetwork TO jornada_worker_role;
END;

-- plat.Municipality (06 ENT-Municipality, 05 §7.2; BLK-F1-010 parte 10c-2): los municipios del Marco Geoestadístico del INEGI con su límite, para la
-- geocodificación inversa local, sin tenant ni datos personales (es geografía pública).
--   jornada_app_role: SELECT, lo que lee IMunicipalityLocator (el centro de trabajo y, con 10d, el marcaje); el worker lo hereda.
--   jornada_worker_role: además DELETE e INSERT, lo que pide el job mensual (MunicipalitiesJob, parte 10c-3) para reemplazar todas las filas en una
--   transacción con INSERT ... SELECT desde una tabla temporal de su conexión (que no pide permisos). Sin UPDATE ni ALTER: nadie edita una fila.
IF OBJECT_ID(N'plat.Municipality', N'U') IS NOT NULL
BEGIN
    GRANT SELECT ON plat.Municipality TO jornada_app_role;
    GRANT DELETE, INSERT ON plat.Municipality TO jornada_worker_role;
END;

-- plat.PublicVerificationRecord (06 ENT-PublicVerificationRecord; BLK-F1-031 parte 31d): el registro público de los códigos de verificación de los
-- documentos firmados, que /verify lee sin sesión. Tiene TenantId pero está exenta de RLS (06 §4.2: la página de verificación lee entre tenants), así que
-- solo estos permisos la limitan; no guarda datos personales (la razón social solo de una persona moral).
--   jornada_app_role: SELECT, lo que leerá la verificación pública del Api (IPublicVerificationRecords, parte 31e); el worker lo hereda para la
--   idempotencia de su consumidor.
--   jornada_worker_role: además INSERT, lo que pide el consumidor de RegisterPublicVerificationV1 (el comando que Reporting escribe en el outbox al
--   completar una exportación, 07 §5.2). Sin UPDATE ni DELETE: un registro nunca cambia ni se borra. SUPUESTO: la revocación (RevokedAtUtc) llega con su
--   flujo y su permiso de columna, y la baja del registro con la retención del ExportJob (nota de BLK-F1-031, §12).
IF OBJECT_ID(N'plat.PublicVerificationRecord', N'U') IS NOT NULL
BEGIN
    GRANT SELECT ON plat.PublicVerificationRecord TO jornada_app_role;
    GRANT INSERT ON plat.PublicVerificationRecord TO jornada_worker_role;
END;

-- plat.FeatureFlag (06 ENT-FeatureFlag; BLK-F2-004 parte 4i-3b-1, decisión del dueño del 31-dic-2026, opción (a)): la tabla de BLK-F3-007 adelantada sin su
-- API, sin tenant ni datos personales. Hoy solo se lee su fila global de la marca del corte de 19h a 4i (06 ENT-ApprovalRoute, «Corte de 19h a 4i»).
--   jornada_app_role: solo SELECT, lo que lee IApprovalsCutover (el consumidor de OpenApprovalV1 en el worker, que lo hereda, y el Api cuando lo necesite).
--   Nadie más: sin INSERT, UPDATE ni DELETE para ningún rol de la aplicación, porque nada en el código escribe una fila. SUPUESTO: la registra el despliegue
--   con el principal del migrador o del dueño de la base, fuera de la aplicación (nota de BLK-F2-004, §24), hasta que BLK-F3-007 traiga su API y su permiso.
IF OBJECT_ID(N'plat.FeatureFlag', N'U') IS NOT NULL
BEGIN
    GRANT SELECT ON plat.FeatureFlag TO jornada_app_role;
END;
