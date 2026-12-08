# BLK-F1-020 — Convenio, aviso de privacidad, DPA y consentimientos (Compliance)

> **Estado (8-dic-2026):** en curso. Partes 20a (núcleo puro, §1), 20b (esquema `compl`, §2), 20c (DPA, §3), 20d-1 (administración del convenio, §4), 20d-2 (avance de la aceptación, §5) y 20e (administración del aviso de privacidad, §6) fusionadas; partes 20f-1 (el convenio del trabajador, §7), 20f-2 (el aviso y los consentimientos del trabajador, §8), 20g (la aceptación en papel, CCT o reglamento registrada por RH, §9) y 20h (`NoAgreement` desde Compliance, §10) en revisión; 20i-1 (la web de administración del convenio y del DPA, §11) en revisión; 20i-2 (el avance de la aceptación y la aceptación en papel en la web, §12) en este PR.
>
> **Desviación del plan, aprobada por el dueño (8-dic-2026, "Adelantar sin la app"):** 10 hace depender este bloque de BLK-F1-012 (app móvil), que sigue detrás de BLK-F1-011 (credenciales de Play Integrity y atestación nativa). Como en los bloques anteriores de F1 ("Adelantar F1", 3-dic-2026), se hace todo lo que no necesita la app: el backend del módulo `Compliance`, la web de administración (UX-097) y UX-002 y UX-003 en el portal web del trabajador (`[WT]`). La variante móvil de UX-002 y UX-003 llega con BLK-F1-012. Lo que dependa del dispositivo (`DeviceId` de la aceptación, reautenticación local) lleva su `SUPUESTO:` visible en el PR de su parte.
>
> El bloque (10 BLK-F1-020) da la evidencia del "registro acordado" (art. 132 fr. XXXIV LFT, NRM-014, NRM-015, RN-168, RN-189, D15) y el cumplimiento de la LFPDPPP desde el primer uso (PRV-001, PRV-004…007, PRV-034, PRV-036). Ya existen: el esquema `compl` con la bitácora encadenada (`compl.AuditEntry`, `compl.AuditEntryNetwork`), los tipos `AgreementAccepted` y `ConsentRecorded` de la cadena (`LedgerEntryTypes`, `jornada-ledger/v1`), los permisos `Agreement.AcceptOwn`, `Agreement.View` y `Agreement.Manage` (`PermissionMatrix`), y la bandera `NoAgreement` del motor de jornada, que hoy se pone en todas las jornadas porque nadie tiene convenio (`WorkdayInputsReader`, BLK-F1-017). Plan de partes:
>
> 1. **20a — núcleo puro** (§1): secciones obligatorias del convenio (NRM-015) y del aviso integral (PRV-004); variables de las plantillas, texto canónico y hash del documento exacto; máquina de las versiones (RN-189) y versión pendiente (PRV-007); estado del trabajador ante el convenio (RN-168), máquina de la aceptación y versión vigente en un instante; consentimientos separados y revocables y aviso pendiente (RF-ADM-014, PRV-005); condiciones para publicar (NRM-015, PRV-004, PRV-036). Sin esquema ni endpoints.
> 2. **20b — esquema `compl`:** `TimeRecordingAgreement`/`Version` (contenido inmutable al publicar), `AgreementAcceptance` (append-only), `EmployeeAgreementStatus` (proyección), `PrivacyNotice`/`Version`, `ConsentEvent` (append-only) y `DpaAcceptance` (append-only), con RLS, clases de tabla y restricciones escritas desde el dominio.
> 3. **20c — DPA:** `GET /dpa` y `POST /dpa/accept` con evidencia en la bitácora (PRV-001), y la guardia `DpaNotAccepted` (409) en los comandos de alta e invitación de Organization (05 §3.5, TST-093 `PRV_001_…`).
> 4. **20d — convenio, administración**, en dos PR. **20d-1** (§4): `/agreements` (crear, borrador, publicar con la lista de NRM-015 y la pregunta de cambio sustancial, retirar) y `AgreementVersionPublishedV1`. **20d-2** (§5): la proyección `compl.EmployeeAgreementStatus`, que sigue cada publicación y retiro, y `GET /agreements/{id}/acceptance-progress` con los trabajadores de la razón social.
> 5. **20e — aviso de privacidad, administración** (§6): `/privacy-notices` (integral y simplificado, generados de la configuración, PRV-004) con el contacto de datos obligatorio para publicar (PRV-036).
> 6. **20f — trabajador**, en dos PR. **20f-1** (§7): `GET /me/agreement`, `accept` (evidencia RN-161: usuario, hora confiable, IP comprometida con HMAC por ADR-004, hash del documento; entrada `AgreementAccepted`; `AgreementAcceptedV1`), `decline` y la descarga de lo aceptado. **20f-2** (§8): `GET /me/privacy-notice`, `acknowledge` (`ConsentRecorded` con `PrivacyNoticeShown`) y `/me/consents` (otorgar y revocar).
> 7. **20g — aceptación en papel, CCT o reglamento** registrada por RH (`POST /employees/{employeeId}/agreement-acceptances`).
> 8. **20h — `NoAgreement` desde Compliance:** la consulta de la versión vigente de un trabajador en un instante (contrato de Compliance), que reemplaza el `SUPUESTO` de `WorkdayInputsReader`, y el recálculo de la jornada al aceptar. CP-40 de integración.
> 9. **20i — web de administración (UX-097):** editor del convenio con la lista de secciones y las variables, publicar con la pregunta de cambio sustancial, avance con la aceptación en papel, aviso de privacidad con el contacto de datos, y la aceptación del DPA.
> 10. **20j — portal del trabajador (UX-002 y UX-003 en `[WT]`):** el aviso antes de cualquier captura, el convenio con `requireScrollToEnd`, "Ahora no" y la descarga de lo aceptado.
> 11. **20k — cierre:** TST-069, TST-040 (sin la exportación, que es de BLK-F1-030) de punta a punta, los `PRV_###` de TST-093 y la revisión de la trazabilidad.
>
> Fuera del bloque (10): el texto legal (lo valida un abogado, PA-02; aquí solo plantillas con marcadores), la exportación con el convenio (BLK-F1-029 y BLK-F1-030), los recordatorios y alertas a RH (BLK-F1-021), el consentimiento biométrico y la EIPD (F2, D11).
>
> **Decisiones tomadas con `SUPUESTO:` que se llevan como `PREGUNTA ABIERTA` en los PR de sus partes:**
>
> - **Descarga de lo aceptado.** 07 y UX-003 hablan del PDF (`/me/agreement/versions/{versionId}/document`, `RenderedPdfBlobPath`); TST-069 y RF-ADM-013 piden que el trabajador "descargue lo que aceptó". Se propone servir primero el texto exacto cuyo hash es la evidencia (su descarga reproduce el hash) y dejar el PDF, con QuestPDF (licencia "con condición", 05 A-07), para una parte posterior o para BLK-F1-027, que ya trae QuestPDF.
> - **Aviso antes de cualquier captura (PRV-005).** "No puede checar hasta ver el aviso" se cumple en el cliente (el portal muestra UX-002 antes de la pantalla de marcaje); el servidor no rechaza un marcaje por no haber visto el aviso, porque nunca se descarta un marcaje real (D18, invariante 3 de AI-01) y el registro de jornada no se basa en consentimiento (08 S-04).
> - **Documento escaneado de la aceptación en papel.** `EvidenceAttachmentId` apunta a `compl.Attachment`, que llega con BLK-F2-010, y la carga de archivos espera la decisión del dueño de 9f-2. Como en `PA-019-2` (evidencia en texto de la resolución por el empleador), se registra con la referencia en texto (`ExternalReference`) y el escaneo se adjunta cuando exista la carga.
> - **Quién registra la aceptación en papel.** 07 da `POST /employees/{employeeId}/agreement-acceptances` a RH, y `Agreement.Manage` es solo de `TenantAdmin`. Se propone un permiso `Agreement.RecordAcceptance` para RH (en su alcance) y `TenantAdmin`.
> - **Dónde vive el contacto de datos (PRV-036).** 06 no lo modela; se propone guardarlo con el aviso de privacidad de cada razón social.
> - **Texto del DPA.** Es un documento de la plataforma, no del tenant: se versiona en el código con un texto marcado "pendiente de revisión legal" (PA-02) y su hash.
> - **Cambio sustancial.** `IsSubstantial` en la versión publicada (§1), que 06 no tiene.

## 1. Núcleo puro (parte 20a)

| Qué | Dónde | Cómo |
|---|---|---|
| Secciones obligatorias | `Compliance/Domain/Documents/DocumentSections.cs` | Las nueve del convenio (las ocho de NRM-015 más la confirmación periódica de UX-097) y las seis fracciones del art. 15 del aviso integral (PRV-004). Una sección es un encabezado de nivel 2 con el ancla de su clave (`## Medio electrónico de registro {#medio-electronico}`) y algo de texto antes del siguiente encabezado de nivel 1 o 2. `Check` da las presentes y las faltantes, en el orden del catálogo, como `SectionsChecklistJson`. Un `#` dentro de un bloque de código es texto. |
| Plantillas y hash | `Domain/Documents/DocumentTemplate.cs` | Las variables de cada documento (`{razon_social}`, `{metodos_por_modalidad}`, `{plazo_respuesta_correcciones}`…, `{contacto_de_datos}` en el aviso). `Check` rechaza el borrador vacío, el de más de 200,000 caracteres y el que usa una variable que su documento no tiene. `Render` resuelve las variables al publicar y devuelve el texto canónico (LF, NFC, sin BOM) con su SHA-256 (06 `ContentSha256`, la evidencia del documento exacto de RN-161). |
| Versiones | `Domain/Documents/DocumentVersions.cs` | La máquina de RN-189: solo un borrador se edita o se publica; solo la versión vigente se sustituye o se retira. `InForce` da la publicada. `Pending` da la versión que una persona todavía debe aceptar o ver: la vigente, salvo que la última que aceptó o vio sea esa o que no haya una sustancial después (PRV-007). |
| Condiciones para publicar | `Domain/Documents/DocumentPublication.cs` | El convenio, con sus nueve secciones (NRM-015). El aviso integral, con las seis fracciones (PRV-004). Los dos avisos, con el contacto de datos de su razón social (PRV-036). |
| Estado ante el convenio | `Domain/Agreements/AgreementStanding.cs` | `AgreementStandings.Of(actos, versiones)` da el estado de 06 ENT-EmployeeAgreementStatus (`WithoutAgreement`, `Accepted`, `PendingReacceptance`, `Declined`), la última versión aceptada y la pendiente. `Decide` acepta o rechaza un acto: solo sobre la versión pendiente exacta (UX-003), declinar solo por la propia persona (app o web), RH solo registra aceptaciones (papel, CCT o reglamento). `InForceAt` da la versión vigente para la persona en un instante: la última aceptada hasta ese momento (la bandera `NoAgreement`, RN-168). |
| Consentimientos y aviso pendiente | `Domain/Privacy/Consents.cs`, `PrivacyNoticeKind.cs` | Ubicación informativa y comunicaciones, separados y revocables (RF-ADM-014); la biometría es de F2 (D11). `Decide` da `Record`, `Unchanged` o `NotAConsent`. `NoticePending` da la versión del aviso que la persona debe ver antes de cualquier captura (PRV-005), con la misma regla de cambio sustancial (PRV-007). |

Las pruebas viven en el proyecto nuevo `tests/Jornada.Modules.Compliance.Tests` (44).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Las secciones se detectan por un ancla explícita, no por las palabras del título.** NRM-015 y UX-097 dicen qué debe cubrir el documento, no cómo reconocerlo, y el título es texto libre que el abogado puede reescribir (PA-02). El editor de UX-097 inserta cada sección con su ancla, que queda en el Markdown y por tanto en el documento cuyo hash es la evidencia. Una sección con solo su encabezado no cuenta: NRM-015 pide su contenido.
- `SUPUESTO:` **El convenio tiene nueve secciones obligatorias:** las ocho de NRM-015 y la confirmación periódica que lista UX-097, porque el resumen semanal está activo por defecto (D21) y RF-ADM-013 lo nombra entre lo que el convenio debe decir.
- `SUPUESTO:` **Una variable es un nombre en minúsculas `snake_case` entre llaves y no hay escape.** El ancla de una sección (`{#clave}`) no es variable. Un nombre que el documento no tiene se rechaza al guardar el borrador, así que una versión publicada nunca lleva una variable sin resolver.
- `SUPUESTO:` **Las variables se resuelven una vez, al publicar, con la configuración de la razón social en ese momento.** El texto publicado no cambia después (06: "inmutable al publicar"); un cambio de configuración pide una versión nueva, como PRV-007 pide de cualquier cambio.
- `SUPUESTO:` **El texto canónico tiene fin de línea LF, está en Unicode NFC y no tiene BOM**, para que dos textos que una persona no distingue tengan el mismo hash. Nada más se toca, ni los espacios al final de una línea.
- `SUPUESTO:` **Al publicar, el administrador dice si el cambio es sustancial** (UX-097: "¿Es un cambio sustancial? Todas las personas tendrán que aceptarlo de nuevo."; PRV-007: un cambio sustancial pide aceptar de nuevo, uno menor se notifica). RN-189 pasa toda aceptación a `PendingReacceptance` con cualquier versión nueva; aquí solo con una sustancial. Quien aceptó una anterior la conserva después de una menor, y sus registros siguen ligados a la última que aceptó (03 S-22). Quien nunca aceptó recibe la vigente. La primera versión siempre es sustancial. 06 no tiene la columna (cambio a docs propuesto).
- `SUPUESTO:` **Retirar la versión vigente deja nada por aceptar, y las aceptaciones dadas siguen siendo la evidencia de los registros hechos con ellas:** un convenio retirado no vuelve "no acordados" esos registros.
- `SUPUESTO:` **Declinar no deshace una aceptación anterior ni es definitivo.** Quien aceptó v1 y declina v2 queda `Declined` con v1 aceptada, y sus registros siguen ligados a v1 (RN-168). Puede aceptar la misma versión después (UX-003: "Puedes hacerlo después desde Mis documentos"), y una versión sustancial nueva le pregunta otra vez. Declinar otra vez la versión ya declinada se rechaza (`InvalidStateTransition`).
- `SUPUESTO:` **RH registra en papel, CCT o reglamento solo la versión pendiente**, la misma regla que la persona: el papel debe llevar el documento exacto cuyo hash se guarda.
- `SUPUESTO:` **La versión vigente para una persona en un instante es la última que aceptó hasta ese instante**, sin importar lo que vino después. La jornada usa el instante de su primer marcaje (parte 20h, §10).
- `SUPUESTO:` **Otorgar un consentimiento ya otorgado, o revocar uno no otorgado, no registra nada** y responde con el estado actual. Un consentimiento nunca otorgado cuenta como no otorgado.
- `SUPUESTO:` **El aviso simplificado no tiene secciones obligatorias propias:** lo que debe decir viene de la configuración (UX-002) y la pantalla agrega el enlace al integral. Sí necesita el contacto de datos, que UX-002 muestra.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| NRM-015, TST-069 (la parte U: una plantilla sin una sección obligatoria no se publica) | `DocumentSectionsTests.NRM_015_TST_069_an_agreement_without_one_of_its_sections_cannot_be_published` (9 casos); `NRM_015_an_agreement_with_its_nine_sections_can_be_published` |
| PRV-004 (las seis fracciones del art. 15) | `DocumentSectionsTests.PRV_004_a_full_notice_without_one_of_the_fractions_of_art_15_cannot_be_published` (6 casos) |
| PRV-036 (sin contacto de datos no se publica el aviso) | `DocumentSectionsTests.PRV_036_a_notice_without_the_data_contact_of_its_employer_cannot_be_published` |
| NRM-014, RN-161 (hash del documento exacto) | `DocumentTemplateTests.NRM_014_publishing_resolves_every_variable_and_hashes_the_exact_text_that_is_read` y dos más del texto canónico |
| RF-ADM-013 (plantilla con variables) | `DocumentTemplateTests.RF_ADM_013_a_draft_may_insert_only_the_variables_of_its_kind_of_document` |
| RN-189 (máquina de versiones y de aceptación) | `DocumentVersionsTests.RN_189_only_a_draft_is_edited_or_published_and_only_the_version_in_force_is_superseded_or_retired`; `AgreementStandingTests.RN_189_…` (2) |
| RN-168, CP-40 (la parte U: v1 vigente con v2 pendiente y trabajador nuevo sin convenio) | `AgreementStandingTests.CP_40_with_v2_published_whoever_accepted_v1_stays_tied_to_it_pending_v2_and_a_new_worker_has_no_agreement`; `RN_168_the_version_in_force_at_an_instant_is_the_last_accepted_at_or_before_it` |
| D15 (declinar no bloquea ni deshace) | `AgreementStandingTests.D15_declining_is_recorded_without_undoing_an_earlier_acceptance_and_is_not_terminal` |
| PRV-007 (cambio sustancial y menor) | `DocumentVersionsTests.PRV_007_…`; `AgreementStandingTests.PRV_007_…`; `ConsentsTests.PRV_005_PRV_007_the_notice_is_shown_first_and_again_only_after_a_substantial_version` |
| RF-ADM-014, D11 (consentimientos separados y revocables; sin biometría en el MVP) | `ConsentsTests.RF_ADM_014_location_and_communications_are_granted_and_revoked_separately`; `D11_biometrics_and_the_notice_shown_are_not_consents_a_person_grants_in_the_MVP` |

No registra requisitos nuevos en los gates: los CA de RF-ADM-013/014 y los criterios PRV de TST-093 se prueban de punta a punta en sus partes (20c a 20k).

### Cambios a docs propuestos (PR de documentación aparte)

- 06 ENT-TimeRecordingAgreementVersion y ENT-PrivacyNotice: columna `IsSubstantial` bit (PRV-007, UX-097), y la forma del ancla de las secciones obligatorias en `SectionsChecklistJson`.
- 03 RN-189: la fila "`Accepted` → nueva versión publicada → `PendingReacceptance`" solo para una versión sustancial; agregar "`Declined` → aceptar la misma versión → `Accepted`".
- 09 UX-097: las anclas de las secciones y el catálogo de variables de cada documento.

## 2. Esquema `compl` (parte 20b)

Migración `AgreementsAndPrivacyNotices` del módulo `Compliance`. Las ocho tablas tienen `TenantId`, así que el RLS genérico (`010_rls.sql`) las cubre sin cambios; las clases de tabla van en `db/security/table-classes.json`. Las restricciones de valores y de forma se escriben desde las enumeraciones y las reglas del dominio de 20a (`Persistence/ComplianceVocabulary.cs`), para que una fila que el dominio rechaza tampoco se pueda insertar, la escriba quien la escriba.

| Tabla | Clase | Qué guarda y qué asegura |
|---|---|---|
| `compl.TimeRecordingAgreement` | `Mutable` | Un convenio por razón social (`CIX_…` único en `(TenantId, EmployerId)`), con su título y el borrador (`DraftMarkdown`, hasta 200,000 caracteres como `DocumentTemplate`). |
| `compl.TimeRecordingAgreementVersion` | `ContentImmutable` (solo `Status`) | Una versión por publicación: número por convenio (único), `Status` en `Published`, `Superseded` o `Retired`, texto publicado, `ContentSha256`, `SectionsChecklistJson` (arreglo JSON), `IsSubstantial` (la primera siempre sustancial), quién y cuándo publicó. A lo más una `Published` por convenio (índice único filtrado `UQ_…_InForce`, RN-189). |
| `compl.AgreementAcceptance` | `AppendOnly` | Cada acto de aceptar o declinar. Declinar solo por la propia persona (`App` o `Web`, D15). La evidencia según el canal: la app y la web sin referencia ni adjunto; el papel con su referencia o su escaneo; el CCT y el reglamento con su cláusula (RN-168). Solo la app lleva dispositivo. Actor siempre un usuario; `ReauthAtUtc` no después del registro; `LedgerSeq` ≥ 1. |
| `compl.EmployeeAgreementStatus` | `Projection` | El estado de cada persona por razón social (PK de 06). La forma de cada estado: sin convenio no hay versión aceptada; aceptado sin pendiente; reaceptación pendiente con las dos; declinado con pendiente, aceptada antes o no. La aceptada y la pendiente nunca son la misma. |
| `compl.PrivacyNotice` | `Mutable` | Un aviso por razón social, con el contacto de datos (PRV-036) y los borradores del integral y del simplificado. |
| `compl.PrivacyNoticeVersion` | `ContentImmutable` (solo `Status`) | Como la versión del convenio, con `Kind` (`Full`, `Simplified`); el número y la versión vigente son por aviso y tipo. |
| `compl.ConsentEvent` | `AppendOnly` | El aviso mostrado (`PrivacyNoticeShown` con `Shown` y siempre con su versión) o un consentimiento otorgado o revocado (PRV-005, PRV-006). Lo registra la persona con su usuario; un quiosco solo registra el aviso mostrado y se nombra como dispositivo (UX-062). |
| `compl.DpaAcceptance` | `AppendOnly` | Una aceptación por tenant y versión del DPA (único), firmada por el administrador que la registra (`ActorUserId = AcceptedByUserId`, PRV-001). |

Las referencias entre tablas del tenant son llaves foráneas compuestas sobre `(TenantId, Id)`: una llave foránea se revisa sin RLS, y una sobre el `Id` solo dejaría colgar la fila de un tenant de la de otro (MINOR de #120). Las versiones apuntan a su convenio o aviso; la aceptación y el estado, a la versión del convenio; el evento de consentimiento, a la versión del aviso.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El borrador vive en la fila del convenio o del aviso y una versión nace publicada.** 06 pone `Draft` entre los estados de la versión, pero una versión de contenido inmutable no puede ser un borrador que se edita: el borrador se guarda en `DraftMarkdown` (o `FullDraftMarkdown` y `SimplifiedDraftMarkdown`) y publicar inserta la versión con el texto resuelto (§1, `DocumentTemplate.Render`). Así la clase `ContentImmutable` no necesita excepciones y `Draft` nunca aparece en la tabla.
- `SUPUESTO:` **Sin `CurrentVersionId` en el convenio.** La versión vigente es la única `Published` del convenio (o del aviso y tipo), que asegura el índice único filtrado; una columna aparte en una tabla `Mutable` podría contradecirla.
- `SUPUESTO:` **Un aviso por razón social, con el tipo en la versión.** 06 dice "misma forma que el convenio" y pone `Kind` en la versión: el número de versión y la vigente son por aviso y tipo, y el integral y el simplificado avanzan por separado. El contacto de datos (PRV-036) vive en el aviso de la razón social.
- `SUPUESTO:` **`RenderedPdfBlobPath` no se crea todavía.** Llega con la parte del PDF (la descarga de lo aceptado sirve primero el texto exacto, ver arriba), como una columna nueva que admite nulos (expand).
- `SUPUESTO:` **El quiosco solo registra el aviso mostrado.** Un consentimiento (ubicación, comunicaciones) siempre lo da la persona con su usuario; el sistema nunca registra uno. `Biometric` queda en el vocabulario de 06, pero el dominio lo rechaza en el MVP (D11).
- `SUPUESTO:` **El DPA se acepta una vez por versión.** Aceptar otra vez la misma versión se rechaza (índice único); la parte 20c responde con la aceptación existente.
- `SUPUESTO:` **`EmployeeAgreementStatus` no lleva llave foránea a la razón social ni al trabajador**, como las demás proyecciones de otros módulos: Organization es otro módulo (05 §3.5) y la proyección se reconstruye desde las aceptaciones.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| SEC-005, TST-046 (append-only y contenido inmutable) | `AgreementSchemaTests.SEC_005_of_a_version_only_its_status_changes_and_the_acceptances_the_consents_and_the_dpa_are_append_only` |
| SEC-002, TST-049 (aislamiento) | `AgreementSchemaTests.SEC_002_the_agreements_the_notices_and_the_standings_of_a_tenant_are_invisible_and_closed_to_another`; `TenantIsolationTests` con las ocho tablas sembradas para los dos tenants |
| RN-189 (a lo más una vigente; versión del mismo tenant) | `AgreementSchemaTests.RN_189_…`; `ComplianceVocabularyTests.RN_189_a_version_row_is_born_published_so_it_never_takes_the_draft_status` |
| RN-168, D15 (evidencia por canal; solo la persona declina; forma del estado) | `AgreementSchemaTests.RN_168_D15_…`, `RN_168_the_standing_…`; `ComplianceVocabularyTests.D15_…`, `RN_168_every_standing_the_domain_reaches_fits_the_shape_of_its_status_and_every_status_has_one` (todas las secuencias de hasta tres actos sobre cinco catálogos); `AgreementStandingTests.RN_189_…` con `Cct` e `InternalRegulation` (MINOR 4835240916 de #277) |
| PRV-005, PRV-006 (aviso mostrado y consentimientos) | `AgreementSchemaTests.PRV_005_PRV_006_…`; `ComplianceVocabularyTests.PRV_005_…` |
| PRV-001 (DPA) | `AgreementSchemaTests.PRV_001_a_tenant_accepts_each_version_of_the_dpa_once_signed_by_the_administrator_who_accepts_it` |

### Cambios a docs propuestos (PR de documentación aparte)

- 06 ENT-TimeRecordingAgreement y ENT-PrivacyNotice: el borrador en la fila del documento (`DraftMarkdown`; `FullDraftMarkdown` y `SimplifiedDraftMarkdown`), sin `CurrentVersionId`, y `Draft` fuera de los estados de la versión; el índice único filtrado de la versión vigente.
- 06 ENT-PrivacyNotice: `DataContact` nvc(400) **DP** (PRV-036) y el número de versión por tipo.
- 06 ENT-TimeRecordingAgreementVersion y ENT-PrivacyNoticeVersion: `IsSubstantial` bit (ya propuesto en §1).
- 06 §5.1: las clases de las ocho tablas.

## 3. Contrato de encargo (DPA) y guardia `DpaNotAccepted` (parte 20c)

PRV-001: ningún tenant captura datos de trabajadores sin haber aceptado la versión vigente del contrato de encargo, con evidencia (usuario, versión, hash, fecha e IP). La parte agrega:

- **El texto vigente en código** (`Compliance/Dpa/DpaDocument.cs`): versión `2026-12`, texto canónico (`DocumentTemplate.Canonical`) con las cláusulas de 08 §2 y su SHA-256. Una prueba fija el par versión-hash: cambiar el texto sin cambiar la versión rompe la prueba.
- **`GET /api/v1/dpa`** (`Dpa_Get`): la versión, el texto, su hash y la aceptación del tenant si existe.
- **`POST /api/v1/dpa/accept`** (`Dpa_Accept`, `Idempotency-Key`): recibe la versión y el hash de lo que se leyó, y el nombre y cargo de quien firma. Si no son los vigentes, responde 409 `DpaContentMismatch`. La primera aceptación responde 201 y escribe `compl.DpaAcceptance` y su entrada `DpaAccepted` en la bitácora. Esa entrada lleva la versión, el hash y el cargo en claro, el nombre solo como digest porque es dato personal, y la red de la petición en `AuditEntryNetwork`. Repetirla responde 200 con la misma aceptación y no escribe nada.
- **La guardia** (05 §3.5): `IDpaStatus` vive en `Organization.Contracts` y Compliance la implementa (`DpaStatus`). Las altas (`POST /employees`), los reingresos (`POST /employees/{id}/rehire`) y la impresión de invitaciones (`POST /invitations/print`) la consultan antes que nada y responden 409 `DpaNotAccepted` mientras no haya aceptación de la versión vigente. Sin Compliance registrado, Organization usa `NoDpaStatus`, que siempre rechaza (falla cerrado).
- **Pruebas de integración:** `ApiServer.StartAsync` siembra con SQL la aceptación de los tenants A y B (sin entrada en la bitácora, para no mover sus secuencias). La prueba de PRV-001 la desactiva (`dpaAccepted: false`). La siembra E2E acepta el DPA en el tenant de Playwright.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El texto del DPA vive en código, versionado, mientras PA-02 (revisión legal) no lo apruebe.** Lleva el aviso "Pendiente de revisión legal (PA-02)". Una versión nueva es un cambio de código con versión y hash nuevos, y obliga a aceptar otra vez.
- `SUPUESTO:` **Las dos rutas usan `Agreement.Manage` (solo ADM).** 07 da las dos rutas al administrador, pero §2.3 no tiene una fila propia para ellas.
- `SUPUESTO:` **El código nuevo es 409 `DpaContentMismatch`,** para cuando la versión o el hash leídos no son los vigentes. No está en el catálogo de 07 §1.5.
- `SUPUESTO:` **Volver a aceptar la misma versión responde 200 con la aceptación existente,** sin escribir una fila nueva ni otra entrada en la bitácora. Dos aceptaciones simultáneas: la segunda responde 409 `InvalidStateTransition` (índice único).
- `SUPUESTO:` **El reingreso también pasa por la guardia.** 05 §3.5 nombra "alta e invitación". Un reingreso vuelve a capturar datos de una persona, así que se trata como alta.
- `SUPUESTO:` **La guardia corre antes de validar contra la base.** Un tenant sin DPA recibe 409 aunque la petición nombre trabajadores o razones sociales inexistentes, así la respuesta no revela qué existe.
- `SUPUESTO:` **`IDpaStatus` vive en `Organization.Contracts` y Compliance lo implementa.** Organization solo puede consumir el puerto `Retention` de Compliance (`ContractWhitelist`), así que el puerto se declara del lado que lo necesita. El precedente es `IApprovalSubjectProvider`.
- `SUPUESTO:` **La importación CSV y el envío de invitaciones por correo o SMS pasarán por la guardia cuando existan** (9f-2 y 9g). Hoy la impresión es la única forma de invitar, y no hay endpoint de importación.
- `x-sec` solo admite `SEC-*` (`OpenApiDocumentTests`), así que PRV-001 va en las descripciones. El `x-rf` de las rutas del DPA es RF-PLT-001, cuya traza es PRV-001 (02 §8.15).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| PRV-001 (versión fijada por hash; texto canónico; aceptación válida) | `DpaDocumentTests.PRV_001_the_text_of_a_version_is_pinned_by_its_hash…`, `PRV_001_the_text_is_canonical…`, `PRV_001_an_acceptance_names_the_version_and_the_hash_read_and_who_signs` |
| PRV-001 (409 `DpaNotAccepted` en alta, reingreso e invitación; aceptación con evidencia en la bitácora; una por versión; por tenant) | `StructureEndpointsTests.PRV_001_no_worker_is_created_rehired_nor_invited_until_an_administrator_accepts_the_dpa_in_force_once_per_tenant` |
| SEC-029, SEC-003 (TST-050) | `Tst050Tests` con los fixtures `Dpa_Get` y `Dpa_Accept` |
| RN-189 (checks del aviso que faltaban: primera versión sustantiva, número, estado, contenido y borradores largos; MINOR 4835643343 de #278) | `AgreementSchemaTests.RN_189_…` |

PRV-001 queda registrado en `tools/gates/implemented-sec.txt` (TST-093).

### Cambios a docs propuestos (PR de documentación aparte)

- 07 §1.5: el código `DpaContentMismatch` (409).
- 07 §2.3: una fila para el DPA (`Agreement.Manage`, ADM).
- 05 §3.5: la guardia también cubre el reingreso, y el puerto `IDpaStatus` vive en `Organization.Contracts`.

## 4. Administración del convenio (parte 20d-1)

RF-ADM-013, RN-189 y NRM-015: el administrador redacta el convenio de cada razón social, lo publica solo con las nueve secciones obligatorias, y cada publicación fija el texto exacto con su hash. La parte agrega, todo con `Agreement.Manage` (solo ADM) en API-Admin-Policies:

- **`GET /api/v1/agreements`** (`Agreements_List`): los convenios del tenant por título, con cursor y filtro `employerId`. Cada uno trae si tiene borrador y su versión vigente. Una razón social que no existe responde 404.
- **`POST /api/v1/agreements`** (`Agreements_Create`, `Idempotency-Key`): crea el convenio de una razón social con su título y, opcionalmente, el primer borrador. Responde 201 con el convenio y su `ETag`. La razón social debe existir (404) y no tener ya convenio (409 `DuplicateAgreement`).
- **`GET /api/v1/agreements/{agreementId}`** (`Agreements_Get`): el convenio con su borrador (texto y SHA-256), la lista de secciones del borrador (presente o no, como la lista de UX-097), el catálogo de variables con cuáles puede llenar el servidor, y todas sus versiones de la más nueva a la más vieja.
- **`GET /api/v1/agreements/{agreementId}/versions/{versionId}`** (`AgreementVersions_Get`): una versión publicada con su texto exacto, su hash y sus secciones. Una versión sustituida o retirada conserva su texto.
- **`POST /api/v1/agreements/{agreementId}/versions`** (`Agreements_SaveDraft`, `Idempotency-Key` e `If-Match`): guarda el título y el borrador de la siguiente versión. El texto se guarda canónico (LF, NFC) y se valida contra el catálogo de variables del convenio.
- **`POST /api/v1/agreements/{agreementId}/publish`** (`Agreements_Publish`, `Idempotency-Key` e `If-Match`): convierte el borrador en la versión vigente. Sin borrador responde 409 `InvalidStateTransition`. Una variable sin fuente responde 422 `TemplateVariableUnavailable`. El texto resuelto sin todas las secciones responde 422 `AgreementSectionsMissing` con sus nombres. La primera versión siempre es sustancial; a partir de la segunda, el administrador debe decir si el cambio lo es (400 `isSubstantial`). La versión vigente anterior pasa a `Superseded`, el borrador se vacía y se escribe `AgreementVersionPublishedV1` en el outbox, en la misma transacción, solo con ids, número y si es sustancial.
- **`POST /api/v1/agreements/{agreementId}/retire`** (`Agreements_Retire`, `Idempotency-Key` e `If-Match`): retira la versión vigente sin sucesora. Sin versión vigente responde 409 `InvalidStateTransition`.
- **Bitácora:** `AgreementCreated`, `AgreementDraftSaved`, `AgreementVersionPublished` y `AgreementVersionRetired`, con el título, el número, el estado y los hashes; el texto del borrador nunca, solo su SHA-256.
- **`IOrganizationQueries.GetEmployerLegalNameAsync`:** la razón social de un empleador, para resolver `{razon_social}` al publicar.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El borrador vive en el convenio (20b), así que `POST /{id}/versions` guarda el borrador de la siguiente versión** y `POST /{id}/publish` lo convierte en la vigente. 07 nombra las dos rutas sin decir qué guarda cada una.
- `SUPUESTO:` **Los cambios llevan `If-Match` además del `Idempotency-Key` de 07.** Dos administradores que editan el mismo borrador no se pisan, y lo que se publica es el borrador que se revisó (412 `ConcurrencyConflict`, 428 sin el encabezado).
- `SUPUESTO:` **`GET /{id}`, `GET /{id}/versions/{versionId}` y `POST /{id}/retire` no están en 07.** El editor de UX-097 lee el convenio y sus versiones, y la máquina de RN-189 (20a) permite retirar la versión vigente.
- `SUPUESTO:` **Solo `{razon_social}` se resuelve al publicar.** Las políticas detrás de las demás variables (`{plazo_respuesta_correcciones}`, `{metodos_por_modalidad}`…) se fijan por grupo de políticas, centro o trabajador, no por razón social, o todavía no existen (resumen semanal, tiempo de traslado, conservación por categoría). Un convenio por razón social no puede imprimir un solo valor sin inventarlo. Siguen en el catálogo del editor marcadas "no disponible", y un borrador que las usa se guarda pero no se publica (422 `TemplateVariableUnavailable`) hasta que su fuente exista.
- `SUPUESTO:` **Los códigos nuevos son 409 `DuplicateAgreement` (sigue a `DuplicateEmployerRfc`), 422 `AgreementSectionsMissing` y 422 `TemplateVariableUnavailable`.** 07 dice "publicar exige secciones NRM-015" sin código.
- `SUPUESTO:` **Las secciones se revisan sobre el texto ya resuelto**, que es el que se publica y cuyo hash es la evidencia.
- `SUPUESTO:` **Retirar no deshace aceptaciones:** las ya dadas siguen siendo la evidencia de los registros hechos bajo esa versión, y no queda nada que aceptar.
- `SUPUESTO:` **La lista con un `employerId` que no existe responde 404** y no una lista vacía, como las demás rutas que nombran un id.
- `x-sec` lleva SEC-029 (matriz) y SEC-045 (la bitácora del cambio); NRM-015 y RN-189 van en las descripciones.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RF-ADM-013, NRM-015, RN-189 (crear, borrador, publicar solo con las nueve secciones y variables con fuente, hash del texto exacto, cambio sustancial, sustituir, retirar, bitácora sin texto, outbox con ids, aislamiento) | `StructureEndpointsTests.RF_ADM_013_an_administrator_publishes_the_agreement_of_an_employer_only_with_the_sections_of_nrm_015_and_each_version_fixes_its_text` |
| SEC-029, SEC-003 (TST-050) | `Tst050Tests` con los fixtures `Agreements_List`, `Agreements_Create`, `Agreements_Get`, `AgreementVersions_Get`, `Agreements_SaveDraft`, `Agreements_Publish` y `Agreements_Retire` |

### Cambios a docs propuestos (PR de documentación aparte)

- 07 §1.5: los códigos `DuplicateAgreement` (409), `AgreementSectionsMissing` (422) y `TemplateVariableUnavailable` (422).
- 07 §3 API-Admin-Policies: `GET /agreements/{id}`, `GET /agreements/{id}/versions/{versionId}` y `POST /agreements/{id}/retire`, `If-Match` en los cambios, y qué guarda `POST /{id}/versions`.
- 09 UX-097: las variables sin fuente se muestran "no disponible" y bloquean la publicación.

## 5. Avance de la aceptación del convenio (parte 20d-2)

RF-ADM-013 CA1 y RN-168: RH, el administrador y el auditor ven, por convenio, quién lo aceptó, quién tiene pendiente una versión sustancial, quién la rechazó y quién nunca aceptó. La parte agrega:

- **`GET /api/v1/agreements/{agreementId}/acceptance-progress`** (`Agreements_AcceptanceProgress`, `Agreement.View`: HR y AUD en su alcance, ADM en todo el tenant; API-Admin-Policies). Responde la versión vigente, los totales (`workers`, `withoutAgreement`, `accepted`, `pendingReacceptance`, `declined`) y una página de trabajadores con su número, nombre, estado, versión aceptada y versión pendiente. Filtro `status` (uno de los cuatro estados), `limit` y `cursor`. Un estado desconocido o un cursor de otro filtro responden 400; un convenio que no existe o de otro tenant, 404.
- **Proyección `compl.EmployeeAgreementStatus`** (`AgreementStandingProjector`): por cada trabajador con actos sobre el convenio, el estado que da `AgreementStandings.Of` (20a) con sus actos y las versiones publicadas. Se recalcula al entregar `AgreementVersionPublishedV1` o el nuevo `AgreementVersionRetiredV1`, dentro de la transacción del inbox, con el convenio bloqueado (`UPDLOCK, HOLDLOCK`) para que dos entregas del mismo convenio no se crucen. Solo escribe las filas que cambian. Una entrega repetida o tardía (por ejemplo, la publicación de una versión que llega después de su retiro) reconstruye las filas como están las versiones al correr. La proyección y el avance leen solo las columnas que usan de cada versión, sin su texto (ajuste de 20e por la revisión de 20d-2).
- **`AgreementVersionRetiredV1`** (`Compliance.Contracts`): el retiro de 20d-1 ahora también escribe en el outbox, en la misma transacción, solo con ids.
- **`IOrganizationQueries.ListEmployerWorkersAsync`:** los trabajadores con relación laboral vigente en la razón social en la fecha de Ciudad de México, con su número, ordenados por número.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La proyección es dispersa: solo tiene fila quien aceptó o rechazó alguna versión.** Quien no tiene fila está `WithoutAgreement` con la versión vigente pendiente, que es lo que da `AgreementStandings.Of` sin actos. 06 llama a la tabla "reconstruible desde AgreementAcceptance", y Organization no publica eventos de alta ni de traslado con los que Compliance pudiera escribir una fila por trabajador. El avance lee de Organization a los trabajadores de la razón social y de aquí las filas.
- `SUPUESTO:` **El avance cuenta a los trabajadores vigentes hoy en la razón social y dentro del alcance de quien consulta.** Un trabajador dado de baja ya no aparece, aunque sus aceptaciones siguen en `AgreementAcceptance` como evidencia.
- `SUPUESTO:` **La lista va por número de empleado y luego por id**, con un cursor ligado al convenio y al filtro. Los totales cuentan a todos los trabajadores al alcance, sin importar el filtro, para que UX-097 muestre el avance y la página a la vez.
- `SUPUESTO:` **La proyección sigue a una publicación o un retiro a través del outbox, un momento después.** Mientras tanto, quien ya había aceptado muestra el estado de antes del cambio; la versión vigente de la respuesta siempre es la actual.
- `SUPUESTO:` **`AgreementVersionRetiredV1` no está en 07 §5.2.** El estado de los trabajadores cambia cuando la versión vigente se retira (quien la tenía pendiente ya no tiene nada pendiente), así que la proyección lo sigue igual que a `AgreementVersionPublishedV1`.
- La aceptación del trabajador y el registro de RH (20f) escribirán la fila de la persona en su misma transacción con el mismo cálculo.
- `x-sec` lleva SEC-003 (alcance y aislamiento) y SEC-029 (matriz); RN-168 va en la descripción.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RF-ADM-013 CA1, RN-168 (estado de cada trabajador de la razón social y solo de ella, totales, filtro, páginas, alcance por centro, la proyección sigue la publicación de una versión sustancial y el retiro, la publicación entregada tarde no deshace el retiro, filas solo de quien actuó, 404 de otro tenant) | `StructureEndpointsTests.RF_ADM_013_CA1_the_progress_shows_the_standing_of_each_worker_of_the_employer_and_follows_each_change_of_the_version_in_force` |
| SEC-003, SEC-029 (TST-050) | `Tst050Tests` con el fixture `Agreements_AcceptanceProgress` |

### Cambios a docs propuestos (PR de documentación aparte)

- 07 §3 API-Admin-Policies: la forma de la respuesta de `GET /agreements/{id}/acceptance-progress` (totales, página, filtro `status`).
- 07 §5.2: el evento `AgreementVersionRetiredV1`.
- 06 ENT-EmployeeAgreementStatus: la proyección es dispersa (solo quien actuó).

## 6. Administración del aviso de privacidad (parte 20e)

RF-ADM-014, PRV-004 y PRV-036: el administrador parte del aviso integral y del simplificado que genera el producto, escribe lo que el servidor todavía no puede llenar y publica cada uno solo con el contacto de datos personales y, el integral, con las seis secciones del art. 15. La parte agrega, todo con `Agreement.Manage` (solo ADM) en API-Admin-Policies:

- **`GET /api/v1/privacy-notices`** (`PrivacyNotices_List`): los avisos del tenant por id, con cursor y filtro `employerId`. Cada uno trae si tiene contacto de datos y borradores, y la versión vigente de cada tipo. Una razón social que no existe responde 404.
- **`POST /api/v1/privacy-notices`** (`PrivacyNotices_Create`, `Idempotency-Key`): crea el aviso de una razón social con el contacto de datos (opcional al crear) y los borradores. Un borrador que no se envía se genera (`PrivacyNoticeTemplates`): el integral con las seis secciones y el simplificado, los dos con `{razon_social}` y `{contacto_de_datos}`. Responde 201 con el aviso y su `ETag`. La razón social debe existir (404) y no tener ya aviso (409 `DuplicatePrivacyNotice`).
- **`GET /api/v1/privacy-notices/{privacyNoticeId}`** (`PrivacyNotices_Get`): el aviso con el contacto, los dos borradores (texto y SHA-256), la lista de secciones del borrador integral, el catálogo de variables con cuáles puede llenar el servidor, y todas sus versiones de la más nueva a la más vieja.
- **`GET /api/v1/privacy-notices/{privacyNoticeId}/versions/{versionId}`** (`PrivacyNoticeVersions_Get`): una versión publicada con su texto exacto, su hash y sus secciones.
- **`PUT /api/v1/privacy-notices/{privacyNoticeId}`** (`PrivacyNotices_Save`, `If-Match`): reemplaza el contacto y los dos borradores (`null` los vacía). El contacto se guarda sin espacios a los lados (a lo más 400 caracteres, nunca en blanco) y los borradores, canónicos y validados contra el catálogo de variables del aviso. Si nada cambia, no toca la fila (el `ETag` sigue igual) y la bitácora recibe una entrada `PrivacyNoticeSaved` sin cambios, como el borrador del convenio (20d-1).
- **`POST /api/v1/privacy-notices/{privacyNoticeId}/publish`** (`PrivacyNotices_Publish`, `Idempotency-Key` e `If-Match`): convierte el borrador del tipo del cuerpo (`kind`: `Full` o `Simplified`) en su versión vigente. Sin borrador de ese tipo responde 409 `InvalidStateTransition`. Sin contacto de datos responde 422 `DataContactMissing` (PRV-036). Una variable sin fuente responde 422 `TemplateVariableUnavailable`. El integral resuelto sin todas las secciones responde 422 `PrivacyNoticeSectionsMissing` con sus nombres. La numeración y la pregunta de cambio sustancial son por tipo: la primera versión de cada tipo siempre es sustancial y, a partir de la segunda, el administrador debe decir si el cambio lo es (400 `isSubstantial`). La versión vigente anterior del mismo tipo pasa a `Superseded` y el borrador de ese tipo se vacía.
- **Bitácora:** `PrivacyNoticeCreated` (la razón social, el contacto y el SHA-256 de cada borrador), `PrivacyNoticeSaved` (solo lo que cambió: el contacto y el SHA-256 de cada borrador antes y después; vacía si nada cambió) y `PrivacyNoticeVersionPublished` (el aviso, el tipo, el número, el SHA-256 del texto, si es sustancial y la versión sustituida, `supersededVersionId`, que pasa a `Superseded`). No guarda el estado de la versión: la publicada es la vigente y la sustituida queda nombrada. El contacto va como dato personal (`AuditChange.Personal`, nunca en claro) y el texto nunca, solo su SHA-256.
- **Variable `{domicilio_responsable}`** en el catálogo del aviso: el domicilio del responsable que pide la fr. I del art. 15.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El contacto de datos vive en el aviso de cada razón social** (`compl.PrivacyNotice.DataContact`, 20b), como se propuso en el plan: 06 no lo modela. Se guarda el texto que captura el administrador (la persona o el departamento y cómo contactarlo).
- `SUPUESTO:` **El servidor genera los borradores cuando no se envían (PRV-004), con marcadores en lugar del texto legal** (PA-02). Solo `{razon_social}` y `{contacto_de_datos}` se resuelven al publicar. Los datos por método, los días de retención de la foto, los subencargados y el domicilio todavía no tienen una fuente por razón social: siguen en el catálogo marcadas "no disponible", y un borrador que las usa se guarda pero no se publica (422 `TemplateVariableUnavailable`) hasta que el administrador escriba ese texto o exista la fuente.
- `SUPUESTO:` **El contacto se revisa antes que las variables y las secciones**, para que el administrador sepa primero lo que bloquea por ley (PRV-036). El texto publicado lleva el contacto ya resuelto, porque el art. 29 pide que aparezca en el aviso.
- `SUPUESTO:` **Los códigos nuevos son 409 `DuplicatePrivacyNotice`, 422 `PrivacyNoticeSectionsMissing` y 422 `DataContactMissing`.** 07 nombra las rutas sin códigos.
- `SUPUESTO:` **`GET /{id}`, `GET /{id}/versions/{versionId}` y `PUT /{id}` no están en 07**, que solo nombra `GET/POST /privacy-notices` y `/{id}/publish`. El editor de UX-097 lee el aviso, sus versiones y guarda el contacto y los borradores. El guardado es un `PUT` con `If-Match`, como las demás actualizaciones completas del repositorio; publicar lleva además el `Idempotency-Key` de 07.
- `SUPUESTO:` **El tipo se elige en el cuerpo de `publish`**, porque 07 da una sola ruta para los dos avisos. La numeración y el cambio sustancial son por tipo, porque cada uno se muestra y se reconoce por separado (PRV-005, PRV-007).
- `SUPUESTO:` **La publicación del aviso no escribe un evento de integración.** Nadie lo consume todavía; el aviso pendiente del trabajador (20f-2) se calcula al leer, con la versión vigente.
- `SUPUESTO:` **Los avisos no se retiran.** Una razón social siempre necesita un aviso vigente una vez publicado; se reemplaza con una versión nueva.
- `SUPUESTO:` **Leer el aviso también pide `Agreement.Manage`**, como el convenio: el contacto y los borradores son de la administración; el trabajador lee la versión vigente por `/me/privacy-notice` (20f-2).
- `x-sec` lleva SEC-029 (matriz) y SEC-045 (la bitácora del cambio); PRV-004 y PRV-036 van en las descripciones.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RF-ADM-014, PRV-004, PRV-036 (avisos generados con las seis secciones, contacto obligatorio para publicar, variables sin fuente, secciones del art. 15, texto exacto con su hash, numeración y cambio sustancial por tipo, sustituir, bitácora sin el contacto en claro ni el texto, aislamiento) | `StructureEndpointsTests.RF_ADM_014_an_administrator_publishes_the_privacy_notices_of_an_employer_only_with_the_data_contact_and_the_sections_of_art_15` |
| PRV-004, PRV-036 (plantillas generadas) | `PrivacyNoticeTemplatesTests.PRV_004_the_generated_full_notice_has_the_six_sections_of_art_15_and_only_the_variables_of_a_notice`, `PrivacyNoticeTemplatesTests.PRV_036_both_generated_notices_name_the_data_contact_and_the_parts_without_a_source_keep_them_from_being_published_as_they_are` |
| SEC-029, SEC-003 (TST-050) | `Tst050Tests` con los fixtures `PrivacyNotices_List`, `PrivacyNotices_Create`, `PrivacyNotices_Get`, `PrivacyNoticeVersions_Get`, `PrivacyNotices_Save` y `PrivacyNotices_Publish` |

### Cambios a docs propuestos (PR de documentación aparte)

- 06 ENT-PrivacyNotice: el contacto de datos (`DataContact`) y los borradores de cada tipo; `IsSubstantial` y la numeración por tipo en la versión.
- 07 §1.5: los códigos `DuplicatePrivacyNotice` (409), `PrivacyNoticeSectionsMissing` (422) y `DataContactMissing` (422).
- 07 §3 API-Admin-Policies: `GET /privacy-notices/{id}`, `GET /privacy-notices/{id}/versions/{versionId}` y `PUT /privacy-notices/{id}`, `If-Match` en los cambios y `kind` en el cuerpo de `publish`.
- 08 PRV-004: la variable del domicilio del responsable y qué partes del aviso generado quedan para el administrador mientras no tengan fuente.

## 7. El convenio del trabajador (parte 20f-1)

RF-ADM-013, D15, RN-161 y RN-189: el trabajador lee el convenio de la razón social de su relación laboral vigente, acepta o declina la versión exacta que tiene pendiente, y descarga lo que aceptó. La parte agrega, todo con `Agreement.AcceptOwn` (EMP y MGR) en API-Agreement:

- **`GET /api/v1/me/agreement`** (`MyAgreement_Get`): la razón social, el convenio (si existe), el estado de la persona (`WithoutAgreement`, `Accepted`, `PendingReacceptance` o `Declined`, el de `AgreementStandings.Of` de 20a con sus actos), la última versión que aceptó (`accepted`: número, hora, canal y SHA-256) y la que tiene pendiente (`pending`: texto exacto, SHA-256, si es sustancial y cuándo se publicó). Sin relación laboral vigente responde 404.
- **`POST /api/v1/me/agreement/accept`** y **`/decline`** (`MyAgreement_Accept`, `MyAgreement_Decline`, `Idempotency-Key`): el cuerpo lleva el `versionId` y el `contentSha256` que el trabajador leyó. La versión debe ser la pendiente (409 `InvalidStateTransition` si no hay nada pendiente, si es otra, o si ya la declinó) y el hash, el de su texto (409 `AgreementContentMismatch`). Una versión que no es del convenio de su razón social responde 404. Responde 201 con el acto (`AgreementActView`) y el estado que deja; la misma llave repite la respuesta.
- **Evidencia (RN-161) en una sola transacción:** la fila append-only de `compl.AgreementAcceptance` (canal `Web`, la persona como actor, la hora del servidor al milisegundo, el SHA-256 del texto y el compromiso de la IP); la entrada `AgreementAccepted` en la cadena del trabajador con el cuerpo de 06 §5.3 (`action` dice si aceptó o declinó); la fila de la proyección `EmployeeAgreementStatus` (`AgreementStandingProjector.WriteAsync`, sin esperar al outbox); `AgreementAcceptedV1` en el outbox, solo con ids; y la bitácora (`AgreementAccepted` o `AgreementDeclined` sobre `AgreementAcceptance`) con la versión, el número, el canal, el hash y el estado antes y después. El compromiso es `HMAC-SHA256(sal, IP canónica)` (ADR-004) con la misma sal que la bitácora guarda junto a la IP por un año (`AuditRecord.IpSalt`), así que la IP de la bitácora reproduce el compromiso del acto.
- **`GET /api/v1/me/agreement/versions/{versionId}/document`** (`MyAgreement_GetDocument`): el texto exacto de una versión como `text/markdown`, con `Repr-Digest: sha-256=:…:` (RFC 9530) y `Content-Disposition: attachment; filename="convenio-vN.md"`. Se sirve una versión que la persona aceptó por cualquier canal (de cualquier razón social) o la que tiene pendiente hoy; cualquier otra, 404.
- **`IOrganizationQueries.GetEmployersInForceAsync`:** las razones sociales de las relaciones laborales vigentes de una persona en la fecha de Ciudad de México, la contratación más reciente primero.
- **`AgreementAcceptedV1`** (`Compliance.Contracts`): `agreementVersionId`, `agreementId`, `employerId`, `employeeId` y `action` (07 §5.2), para Notifications y para la bandera `NoAgreement` de Attendance (20h).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El convenio de la persona es el de la razón social de su relación vigente hoy; con varias, el de la contratación más reciente.** 07 da una sola ruta `/me/agreement` sin razón social. Quien no tiene relación vigente recibe 404 al leer y al responder, pero conserva la descarga de lo que aceptó.
- `SUPUESTO:` **El estado de la persona se calcula al leer**, con sus actos y las versiones publicadas, igual que la proyección. Así la respuesta nunca muestra el estado de antes de una publicación que el outbox aún no entrega.
- `SUPUESTO:` **El canal es `Web`, sin dispositivo ni reautenticación.** No hay una clave de política que pida reautenticar para el convenio, y la app llega con BLK-F1-012 (canal `App` con su dispositivo).
- `SUPUESTO:` **Solo se responde la versión pendiente y con el hash de su texto** (UX-003: se acepta lo que se mostró). Los códigos son 409 `InvalidStateTransition` y el nuevo 409 `AgreementContentMismatch`; una versión que no es del convenio de su razón social responde 404 para no revelar convenios ajenos.
- `SUPUESTO:` **Aceptar y declinar responden 201 Created**, porque cada uno crea un acto nuevo (append-only), con `Location` a `/me/agreement`.
- `SUPUESTO:` **La descarga es el texto exacto en `text/markdown` y no el PDF.** El hash del texto es la evidencia y su descarga lo reproduce (`Repr-Digest`). El PDF de 07 y UX-003 queda para una parte posterior o para BLK-F1-027, como se propuso en el plan.
- `SUPUESTO:` **La fila de la proyección se escribe en la transacción del acto**, con el convenio bloqueado (`UPDLOCK, HOLDLOCK`) como en la proyección de 20d-2, para que el avance de RH vea el acto en cuanto se confirma.
- `SUPUESTO:` **`AgreementAcceptedV1` lleva además `agreementId` y la acción como enum `AgreementActionCode`.** 07 §5.2 nombra `employeeId` y `action`; el resto son ids para que el consumidor no tenga que leer Compliance. Todavía no tiene consumidor: lo tendrán Notifications y la bandera `NoAgreement` (20h).
- `SUPUESTO:` **La bitácora registra los dos actos con acciones distintas** (`AgreementAccepted` y `AgreementDeclined`) sobre la entidad `AgreementAcceptance`.
- `x-sec` lleva SEC-002 (RLS por tenant), SEC-003 (aislamiento), SEC-028 (rol y alcance: solo lo de la persona del token), SEC-029 (matriz) y, en aceptar y declinar, SEC-045 (la bitácora del acto con la IP).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RF-ADM-013, D15, RN-161, RN-189 (sin relación vigente 404, RH 403, sin convenio, texto exacto con su hash, validación, `AgreementContentMismatch`, versión ajena 404, declinar sin repetir, aceptar después de declinar, réplica idempotente, nada pendiente 409, fila del acto, bitácora con la IP y la sal que reproducen el compromiso, `AgreementAccepted` con `body.action` en la cadena, proyección, `AgreementAcceptedV1`, descarga con `Repr-Digest`, versión sustancial deja `PendingReacceptance`, aislamiento) | `StructureEndpointsTests.RF_ADM_013_the_worker_answers_the_exact_version_pending_and_the_act_keeps_its_evidence_chained_in_their_record` |
| RN-161 (cuerpo de `AgreementAccepted` de 06 §5.3) | `MyAgreementTests.RN_161_the_body_of_AgreementAccepted_carries_the_fields_of_06_with_the_bytes_in_Base64Url_and_no_evidence_for_an_act_of_the_person`, `MyAgreementTests.RN_161_without_an_address_the_body_says_so_with_a_null_commitment` |
| RF-ADM-013 (validación de la respuesta) | `MyAgreementTests.RF_ADM_013_the_answer_names_the_version_read_and_its_hash_as_64_hexadecimal_characters` |
| SEC-002, SEC-003, SEC-028, SEC-029 (TST-050) | `Tst050Tests` con los fixtures `MyAgreement_Get`, `MyAgreement_Accept`, `MyAgreement_Decline` y `MyAgreement_GetDocument` |

### Cambios a docs propuestos (PR de documentación aparte)

- 07 §3 API-Agreement: la forma de `GET /me/agreement` (`accepted`, `pending`, estado), el cuerpo de `accept` y `decline` (`versionId`, `contentSha256`) y su 201; la descarga en `text/markdown` con `Repr-Digest` mientras no exista el PDF.
- 07 §1.5: el código `AgreementContentMismatch` (409).
- 07 §5.2: los campos de `AgreementAcceptedV1` (`agreementId` y la acción).
- 05 (contratos entre módulos): `IOrganizationQueries.GetEmployersInForceAsync`.

## 8. El aviso de privacidad y los consentimientos del trabajador (parte 20f-2)

RF-ADM-014, PRV-005, PRV-006 y PRV-007: el trabajador ve el aviso simplificado de la razón social de su relación vigente antes de cualquier captura y queda registrado que lo vio; otorga y revoca por separado sus consentimientos (ubicación informativa y comunicaciones). Cada evento queda en `compl.ConsentEvent` y en su cadena como `ConsentRecorded`. La parte agrega, todo con `Agreement.AcceptOwn` (la fila de 07 §2.3 de API-Agreement y API-Privacy: EMP y MGR sobre sí mismos) en API-Privacy:

- **`GET /api/v1/me/privacy-notice`** (`MyPrivacyNotice_Get`): la razón social, el aviso (si existe) y su contacto de datos (PRV-036); `simplified`, la versión vigente del aviso simplificado con su texto exacto y su SHA-256; `full`, el resumen de la versión vigente del integral (se descarga con su ruta de documento); `mustAcknowledge`, si debe verlo antes de capturar (`Consents.NoticePending` de 20a sobre las versiones simplificadas de ese aviso); y `lastAcknowledged`, la última versión simplificada que vio. Sin aviso publicado, esos campos son null y `mustAcknowledge` es false. Sin relación laboral vigente responde 404.
- **`POST /api/v1/me/privacy-notice/acknowledge`** (`MyPrivacyNotice_Acknowledge`, `Idempotency-Key`): "Entendido" de UX-002. El cuerpo lleva el `versionId` y el `contentSha256` del simplificado que vio. La versión debe ser la simplificada vigente (409 `InvalidStateTransition`) y el hash, el de su texto (409 `PrivacyNoticeContentMismatch`, nuevo); una versión que no es del aviso de su razón social responde 404. Registra `PrivacyNoticeShown`/`Shown` y responde 201; si ya había visto esa versión responde 200 con ese registro y no escribe nada.
- **`GET /api/v1/me/privacy-notice/versions/{versionId}/document`** (`MyPrivacyNotice_GetDocument`, ruta nueva frente a 07): el texto exacto en `text/markdown` con `Repr-Digest` y `Content-Disposition` (`aviso-de-privacidad-integral-vN.md` o `…-simplificado-vN.md`). Se sirve una versión vigente del aviso de su razón social, o una que la persona vio o sobre la que otorgó o revocó un consentimiento; cualquier otra, 404.
- **`GET /api/v1/me/consents`** (`MyConsents_Get`): `Location` y `Communications`, si están otorgados (su último otorgamiento o revocación en el orden de la cadena), cuándo cambiaron y la versión del integral a la que se refiere ese cambio. Solo quien no es trabajador del tenant recibe 404.
- **`POST /api/v1/me/consents/{purpose}/grant`** y **`/revoke`** (`MyConsents_Grant`, `MyConsents_Revoke`, `Idempotency-Key`): `purpose` es `Location` o `Communications` (400 `ValidationFailed` para `Biometric`, Fase 2 por D11, o cualquier otro). Otorgar lleva en el cuerpo la versión vigente del integral leída y su hash (409 `PrivacyNoticeNotPublished`, nuevo, si no hay integral vigente; 409 `InvalidStateTransition` para otra versión; 409 `PrivacyNoticeContentMismatch` para otro hash). Revocar no lleva cuerpo ni depende del aviso: queda contra la versión y el hash del otorgamiento que termina. Lo que ya está en el estado pedido responde 200 sin escribir (`Consents.Decide`); un cambio responde 201.
- **Evidencia en una sola transacción:** la fila append-only de `compl.ConsentEvent` (la persona como actor `User`, la hora del servidor al milisegundo, la versión y el SHA-256 de lo que leyó, sin dispositivo en la web), su entrada `ConsentRecorded` en la cadena del trabajador con el cuerpo de 06 §5.3 (`purpose`, `action`, `noticeVersionId`, `contentSha256` en Base64Url) y la bitácora (`PrivacyNoticeAcknowledged`, `ConsentGranted` o `ConsentRevoked` sobre `ConsentEvent`) con la IP de la persona guardada un año. Los cambios de una persona se serializan con `sp_getapplock` sobre `compl.ConsentEvent/{employeeId}` (409 `ConsentsBusy`, nuevo, si la espera se agota).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El aviso de la persona es el de la razón social de su relación vigente hoy**, como su convenio (`MyAgreements.PlaceAsync` de 20f-1). Sin relación vigente no hay aviso que ver ni consentimiento que cambiar (404), aunque puede leer sus consentimientos.
- `SUPUESTO:` **Las versiones vistas cuentan solo dentro del aviso de esa razón social.** Quien cambia de razón social ve el aviso de la nueva como la primera vez, porque cambió el responsable de sus datos.
- `SUPUESTO:` **Sin aviso publicado, `mustAcknowledge` es false.** Si el marcaje debe bloquearse mientras la razón social no publique su aviso es una decisión del dueño, y el bloqueo en la captura llega con el marcaje de la app (BLK-F1-012).
- `SUPUESTO:` **Registrar que se vio pide la versión simplificada vigente y el hash de su texto**, con los mismos códigos que el convenio. Una versión vigente que no estaba pendiente (una menor que se notificó) también se registra; una ya vista no se repite.
- `SUPUESTO:` **Otorgar se refiere al aviso integral vigente**, el que distingue las finalidades que requieren consentimiento (art. 15 fr. III): su versión y su hash llegan en el cuerpo. Revocar nunca pide cuerpo ni espera un aviso, y queda contra el otorgamiento que termina.
- `SUPUESTO:` **Una versión nueva del integral no revoca ni vuelve a pedir los consentimientos otorgados.** Lo que se vuelve a mostrar es el simplificado cuando su versión nueva es sustancial (PRV-007).
- `SUPUESTO:` **06 ENT-ConsentEvent no tiene columna para la IP.** Como RF-ADM-014 pide la evidencia de RF-ADM-013, la IP de cada evento queda en su entrada de bitácora (un año, SEC-045), y el evento guarda quién, la hora confiable y el hash de lo leído.
- `SUPUESTO:` **Registrar que se vio, otorgar y revocar responden 201 al escribir y 200 cuando no hay nada que escribir**, como `POST /dpa/accept` (20c), con `Location` a `/me/privacy-notice` o `/me/consents`.
- `SUPUESTO:` **Los códigos nuevos son `PrivacyNoticeContentMismatch`, `PrivacyNoticeNotPublished` y `ConsentsBusy` (409).** 07 §1.5 no tiene ninguno; siguen a `AgreementContentMismatch` y `ScheduleAssignmentsBusy`.
- `SUPUESTO:` **No hay evento de integración.** 07 §5.2 no tiene uno para los consentimientos, y el aviso visto no lo consume nadie todavía.
- `x-sec` lleva SEC-002, SEC-003, SEC-028, SEC-029 y, en las tres escrituras, SEC-045.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RF-ADM-014, PRV-005, PRV-006, PRV-007 (sin relación vigente 404, RH 403, sin aviso, sin integral 409, texto exacto con su hash, `mustAcknowledge`, validación, integral en lugar del simplificado, `PrivacyNoticeContentMismatch`, versión ajena 404, réplica idempotente, ya visto 200, propósito no revocable, otorgar sin cuerpo, otorgar dos veces 200, revocar lo no otorgado 200, revocar 201, filas de `ConsentEvent`, bitácora con la IP, `ConsentRecorded` en la cadena, descargas con `Repr-Digest`, simplificado sustancial vuelve a pedir verlo, aislamiento) | `StructureEndpointsTests.RF_ADM_014_the_worker_sees_the_simplified_notice_before_any_capture_and_grants_and_revokes_their_consents_with_the_evidence_chained` |
| RF-ADM-014 (cuerpo de `ConsentRecorded` de 06 §5.3; estado de un consentimiento en el orden de la cadena; validación de otorgar y revocar) | `MyPrivacyNoticeTests.RF_ADM_014_the_body_of_ConsentRecorded_carries_the_fields_of_06_with_the_hash_in_Base64Url`, `MyPrivacyNoticeTests.RF_ADM_014_the_state_of_a_consent_is_its_last_grant_or_revocation_in_the_order_of_the_chain_even_in_the_same_millisecond`, `MyPrivacyNoticeTests.RF_ADM_014_a_consent_never_granted_or_revoked_is_not_granted_and_has_no_date`, `MyPrivacyNoticeTests.RF_ADM_014_only_location_and_communications_are_granted_or_revoked_and_a_grant_names_the_full_notice_read`, `MyPrivacyNoticeTests.D11_the_refusal_of_biometrics_says_it_comes_in_phase_2` |
| PRV-005 (validación del registro de lo visto) | `MyPrivacyNoticeTests.PRV_005_the_acknowledgement_names_the_version_seen_and_its_hash_as_64_hexadecimal_characters`, `MyPrivacyNoticeTests.PRV_005_an_acknowledgement_without_a_body_is_refused` |
| SEC-002, SEC-003, SEC-028, SEC-029 (TST-050) | `Tst050Tests` con los fixtures `MyPrivacyNotice_Get`, `MyPrivacyNotice_Acknowledge`, `MyPrivacyNotice_GetDocument`, `MyConsents_Get`, `MyConsents_Grant` y `MyConsents_Revoke` |

### Cambios a docs propuestos (PR de documentación aparte)

- 07 §3 API-Privacy: la forma de `GET /me/privacy-notice` y de `GET /me/consents`; el cuerpo de `acknowledge` y de `grant` (`versionId`, `contentSha256`), `revoke` sin cuerpo y sus 201/200; la ruta nueva `GET /me/privacy-notice/versions/{versionId}/document` en `text/markdown` con `Repr-Digest`.
- 07 §1.5: los códigos `PrivacyNoticeContentMismatch`, `PrivacyNoticeNotPublished` y `ConsentsBusy` (409).
- 06 ENT-ConsentEvent: la IP del evento queda en la bitácora; aclarar que `PrivacyNoticeVersionId` de un otorgamiento o una revocación es la versión del integral.
- 03 o 08: si el marcaje se bloquea mientras la razón social no publica su aviso simplificado.

## 9. La aceptación en papel, CCT o reglamento registrada por RH (parte 20g)

RN-189 ("Registrar aceptación en papel, CCT o RIT · RH · documento escaneado o referencia · `Accepted` (canal registrado)") y RN-161: RH registra que un trabajador aceptó la versión del convenio que tiene pendiente con un papel firmado, una cláusula del contrato colectivo o el reglamento interior de trabajo, con la misma evidencia que cuando acepta la persona. La parte agrega:

- **`POST /api/v1/employees/{employeeId}/agreement-acceptances`** (`AgreementAcceptances_Record`, API-Admin-Policies, `Idempotency-Key`): el cuerpo lleva el `versionId`, el `channel` (`Paper`, `Cct` o `InternalRegulation`; `App` y `Web` son de la persona), la `externalReference` (hasta 200 caracteres en una línea: la cláusula del contrato o del reglamento, o el papel firmado y dónde se archiva) y el `contentSha256` del texto de la versión que lleva el papel. Un trabajador que no existe o fuera del alcance de quien llama, o una versión que no existe, responde 404; un trabajador sin relación laboral vigente con la razón social del convenio, una versión que no es la pendiente o nada pendiente, 409 `InvalidStateTransition`; otro hash, 409 `AgreementContentMismatch`. Responde 201 con el acto (`AgreementActView`, el mismo de `accept`) sin `Location`; la misma llave repite la respuesta.
- **Permiso nuevo `Agreement.RecordAcceptance`** (`PermissionMatrix` versión 6): RH en su alcance (`O`) y `TenantAdmin` (`A`). La lectura del convenio sigue con `Agreement.View` y su publicación con `Agreement.Manage`.
- **Evidencia en una sola transacción, como el acto de la persona (20f-1):** la fila append-only de `compl.AgreementAcceptance` con el canal registrado, la referencia (sin espacios en los extremos y en NFC), RH como actor (`User`), la hora del servidor al milisegundo, el SHA-256 del texto y el compromiso de la IP de quien registra; la entrada `AgreementAccepted` en la cadena del trabajador, cuyo `evidenceSha256` (06 §5.3) es ahora el SHA-256 de la referencia; la fila de la proyección `EmployeeAgreementStatus`; `AgreementAcceptedV1` en el outbox; y la bitácora (`AgreementAcceptanceRecorded` sobre `AgreementAcceptance`) con el trabajador, la versión, el número, el canal, el hash, el estado antes y después y la referencia como dato personal (solo su resumen), con la IP y la sal que reproducen el compromiso del acto. El convenio se bloquea (`UPDLOCK, HOLDLOCK`) antes de leer las versiones y los actos, como en el acto de la persona y la proyección.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Quién registra.** 07 da la ruta a "HR" y RN-189 a "RH", pero la fila de 07 §2.3 del convenio da a RH solo lectura (`O R`) y `Agreement.Manage` es solo de `TenantAdmin`. Se agrega el permiso `Agreement.RecordAcceptance` (RH `O`, `TenantAdmin` `A`), como se propuso en el plan; el auditor y nómina leen el avance pero no registran.
- `SUPUESTO:` **Evidencia en texto mientras no hay adjuntos** (decisión `PA-019-2` del dueño para la resolución, aplicada aquí). El documento escaneado (`EvidenceAttachmentId`) espera los adjuntos de BLK-F2-010 y la carga de archivos (9f-2): todo canal lleva su referencia en texto, y `evidenceSha256` de la cadena es su SHA-256, así que la cadena prueba la referencia guardada en la fila. Cuando existan los adjuntos, el papel llevará su escaneo y su hash.
- `SUPUESTO:` **RH registra solo la versión pendiente y con el hash del texto que lleva el papel** (la regla de `AgreementStandings.Decide`, igual que la persona): lo que queda es el texto exacto. La aceptación cuenta desde que se registra (la hora confiable del servidor); 06 no tiene fecha de firma, y una fecha capturada permitiría fechar un registro hacia atrás.
- `SUPUESTO:` **El trabajador debe tener una relación laboral vigente hoy con la razón social del convenio** (409 si no): con varias razones sociales a la vez, RH registra el convenio de cada una. Un trabajador que no existe o fuera del alcance es 404, igual que uno de otro tenant.
- `SUPUESTO:` **La referencia va en la bitácora como dato personal** (solo su resumen), porque es texto libre que podría nombrar a alguien; en la cadena va solo su hash.
- `SUPUESTO:` **Responde 201 sin `Location`**, porque el acto no tiene una ruta de lectura propia para RH (el avance del convenio muestra el estado del trabajador).
- `x-sec` lleva SEC-003 (aislamiento), SEC-029 (matriz) y SEC-045 (la bitácora del acto con la IP).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-189, RN-161, RF-ADM-013 (validación, canal de la persona 400, referencia de varias líneas 400, auditor y nómina 403, trabajador inexistente o fuera del alcance 404, versión inexistente 404, trabajador de otra razón social 409, `AgreementContentMismatch`, registro en papel por el gateway 201 con réplica idempotente, nada pendiente 409, cláusula del CCT por RH de un centro, fila del acto con la referencia recortada, bitácora con el rol, la IP y la sal que reproducen el compromiso y sin la referencia en claro, `AgreementAccepted` con el canal y `evidenceSha256`, proyección, avance, `AgreementAcceptedV1`, aislamiento) | `StructureEndpointsTests.RN_189_HR_registers_the_acceptance_of_the_pending_version_with_the_evidence_of_an_act_of_the_person_and_its_reference_in_the_chain` |
| RN-189 (canales de RH, referencia canónica y su hash, validación del registro) | `AgreementAcceptancesTests.RN_189_HR_registers_only_its_own_channels_written_exactly_as_their_names`, `AgreementAcceptancesTests.RN_189_the_reference_is_kept_without_spaces_at_the_ends_and_in_NFC_so_the_same_text_has_the_same_hash`, `AgreementAcceptancesTests.RN_189_a_blank_reference_or_one_of_several_lines_is_not_kept`, `AgreementAcceptancesTests.RN_189_the_reference_has_up_to_200_characters_after_trimming`, `AgreementAcceptancesTests.RN_189_the_registration_names_the_version_a_channel_of_HR_a_reference_in_one_line_and_the_hash_of_the_text` |
| RN-161 (`evidenceSha256` de lo que registra RH) | `AgreementAcceptancesTests.RN_161_what_HR_registers_carries_as_evidence_the_SHA_256_of_its_reference_with_no_device` |
| SEC-029 (matriz) | `PermissionMatrixTranscriptionTests` con la fila de `Agreement.RecordAcceptance` |
| SEC-003, SEC-029 (TST-050) | `Tst050Tests` con el fixture `AgreementAcceptances_Record` |

### Cambios a docs propuestos (PR de documentación aparte)

- 07 §2.3: la fila del permiso de registrar la aceptación en papel, CCT o reglamento (RH `O`, ADM `A`), o el permiso de la ruta `POST /employees/{employeeId}/agreement-acceptances`.
- 07 §3: el cuerpo de esa ruta (`versionId`, `channel`, `externalReference`, `contentSha256`) y su 201 sin `Location`.
- 06 §5.3 (`AgreementAccepted`): `evidenceSha256` es el SHA-256 de `ExternalReference` mientras no haya documento escaneado.

## 10. `NoAgreement` desde Compliance (parte 20h)

RN-168 ("los registros hechos sin convenio aceptado llevan la bandera `NoAgreement`, que no bloquea nada") y CP-40 (con v2 publicada, quien aceptó v1 y no v2 sigue ligado a v1; un trabajador nuevo sin aceptación tiene `NoAgreement`): la jornada deja de llevar la bandera siempre (`SUPUESTO` de BLK-F1-017 en `WorkdayInputsReader`) y la toma de las aceptaciones del trabajador. La parte agrega:

- **Contrato `IComplianceQueries.GetAgreementAcceptancesAsync(employee, employerId)`** en `Compliance.Contracts` (Attendance puede consumir Compliance, 05 §3.4 y `ContractWhitelist`): devuelve `AgreementAcceptanceHistory`, las aceptaciones del trabajador al convenio de la razón social, ordenadas por instante y número de versión, sin los rechazos (no deshacen una aceptación, D15) y sin importar si la versión ya se retiró (la aceptación sigue siendo la evidencia de lo registrado con ella). `InForceAt(instante)` da la última aceptada hasta ese instante. `AgreementStanding.InForceAt` del núcleo (20a) usa la misma regla, así que el estado de la persona y la jornada no pueden discrepar.
- **La jornada guarda la versión:** `WorkdayDay.Agreement` lleva la historia de la razón social de la relación vigente ese día (`WorkdayInputsReader`, una lectura por razón social); `WorkdayCalculator` toma la versión vigente en el **primer marcaje** de la jornada (orden de RN-021), pone `NoAgreement` solo sin ella y la devuelve en `WorkdayResult.AgreementVersionId`, que `WorkdayRecords` escribe en `att.WorkdayRecord.AgreementVersionId` (columna que ya existía, sin migración). `CalculationVersion` sube a 2.
- **Recálculo al aceptar:** el consumidor `AgreementAcceptedConsumer` de `AgreementAcceptedV1` (el worker de Attendance; declinar no hace nada) encola las fechas del trabajador alrededor del instante del evento con el motivo `AgreementAccepted`: la fecha UTC del evento y la anterior, más un día de cada lado (`RecalcQueuePolicy`), que cubren la fecha local de cualquier zona. La lógica de encolar y pedir el trabajo del tenant, antes en `WorkdayInputsChangedConsumer`, vive ahora en `WorkdayRecalcRequests` y la usan los dos consumidores.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El instante de la jornada es su primer marcaje.** Quien acepta al activar su cuenta y después marca tiene su jornada ligada a lo que aceptó; una aceptación a media jornada liga solo las jornadas que empiezan después (la ya empezada conserva su estado, CP-40 en la parte U). Otras opciones eran el inicio del día local o el último marcaje; la primera marcaría "sin convenio" la jornada de quien aceptó antes de su primer marcaje del día, y la segunda cambiaría la versión de una jornada ya cerrada al aceptar tarde.
- `SUPUESTO:` **El recálculo al aceptar es una red de seguridad.** Como solo cambian las jornadas cuyo primer marcaje es posterior a la aceptación, en la práctica cubre la carrera de un cálculo que leyó Compliance antes de que la aceptación se confirmara, y la jornada de una zona adelantada respecto de UTC.
- `SUPUESTO:` **Las filas de `CalculationVersion` 1 no se recalculan solas.** Llevan `NoAgreement` aunque el trabajador hubiera aceptado; se corrigen con el siguiente recálculo de su fecha (un marcaje, una corrección, la detección de faltantes o una aceptación del convenio); el barrido nocturno de Reporting reconcilia el hecho diario y no recalcula la jornada. No hay un barrido por versión de cálculo, porque todavía no hay datos productivos.
- `SUPUESTO:` **La aceptación en papel cuenta desde que RH la registra** (§9): la jornada anterior a ese registro conserva `NoAgreement`, aunque el papel se haya firmado antes, porque 06 no tiene fecha de firma.
- `SUPUESTO:` **El hecho diario de Reporting no lleva todavía `NoAgreement`.** `rep.DailyEmployeeFact` no tiene la columna (BLK-F1-017 §10 no la incluyó entre las medidas del núcleo); el panel y la exportación con la bandera son de BLK-F1-030 (TST-040 en su parte de exportación). La jornada (`att.WorkdayRecord.HasNoAgreement`) y `WorkdayRecalculatedV1.Flags` sí la llevan.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-168 (la versión vigente en el primer marcaje; sin aceptación, `NoAgreement` sin versión; una aceptación posterior al primer marcaje liga solo la jornada siguiente) | `WorkdayCalculatorTests.RN_168_without_an_agreement_of_register_…`, `RN_168_a_workday_is_tied_to_the_version_accepted_before_its_first_punch_and_carries_no_flag`, `RN_168_the_workday_takes_the_version_in_force_at_its_first_punch_so_an_acceptance_after_it_ties_only_the_next_workday` (4 casos); la propiedad RN-031 de `WorkdayCalculatorPropertyTests` con historias al azar |
| CP-40 (parte U de la jornada) | `WorkdayCalculatorTests.CP_40_with_v2_accepted_on_the_Tuesday_the_Monday_stays_tied_to_v1_and_the_Tuesday_takes_v2` |
| RN-168 (historia de aceptaciones: orden, desempate por número, rechazo de nulos, igualdad, sin rechazos) | `AgreementAcceptanceHistoryTests` (5) |
| RN-168 (cada día lee la historia de la razón social de su relación, una vez por razón social) | `WorkdayInputsReaderTests.RN_168_each_day_carries_the_acceptances_of_the_agreement_of_the_employer_in_force_on_it_read_once_per_employer` |
| RN-168 (la fila guarda la versión y la bandera; `CalculationVersion` 2) | `WorkdayRecordsTests.RN_168_a_workday_without_an_accepted_agreement_keeps_NoAgreement_and_no_version_and_the_event_carries_the_flag`; `RecalculateWorkdayTests.RN_168_the_workday_keeps_the_version_accepted_before_its_first_punch_and_an_acceptance_after_it_is_a_change_only_when_recalculated` |
| RN-168 (`AgreementAcceptedV1` encola las fechas alrededor de la aceptación; declinar no encola nada) | `RecalcQueueTests.RN_168_an_acceptance_of_the_agreement_queues_the_dates_around_it_and_a_decline_queues_nothing` |
| CP-40, TST-040 (la parte de jornadas, con los módulos reales: el convenio y su v2 por la API, las respuestas en `/me/agreement`, `IComplianceQueries` sobre SQL Server, el recálculo al aceptar) | `WorkdayEndToEndTests.CP_40_the_worker_who_accepted_v1_keeps_it_while_v2_is_pending_and_a_worker_without_an_acceptance_has_NoAgreement_until_they_accept` |

### Cambios a docs propuestos (PR de documentación aparte)

- 03 RN-168: qué instante de la jornada decide la versión vigente (el primer marcaje) y que una aceptación posterior no cambia la jornada ya empezada.
- 06 ENT-WorkdayRecord: `AgreementVersionId` es la versión vigente en el primer marcaje; `CalculationVersion` 2.
- 07 §5.2: `AgreementAcceptedV1` lo consume Attendance (recálculo de la jornada).

## 11. Web de administración del convenio (parte 20i-1)

UX-097 en la web de administración, la primera parte de 20i: el convenio de cada razón social (RF-ADM-013, NRM-014, NRM-015, PRV-007) y el contrato de encargo del tenant (PRV-001), sobre los endpoints de 20c y 20d-1, sin cambios en el backend ni en el contrato. El avance de la aceptación con la aceptación en papel (20d-2, 20g) y el aviso de privacidad (20e) llegan en las partes siguientes de 20i. La parte agrega:

- **Entrada en Configuración** "Convenio y contrato de encargo" (`/configuracion/convenio`, `settings.ts`) con el permiso `Agreement.Manage`, el de todas las rutas de `/agreements` y `/dpa` (07, "ADM"; solo `TenantAdmin`). Rutas en `App.tsx`, cada una con `RequirePermission`: `/configuracion/convenio` (lista) y `/configuracion/convenio/nuevo` (alta), que además piden `Organization.View` porque leen las razones sociales; `/configuracion/convenio/contrato-de-encargo` (DPA); `/configuracion/convenio/:agreementId` (editor) y `/configuracion/convenio/:agreementId/versiones/:versionId` (texto de una versión).
- **Lista** (`AgreementsPage`): cada razón social activa (y las inactivas que ya tienen convenio) con el título de su convenio, su estado ("Sin convenio", "Sin versión vigente", "Borrador sin publicar", "Vigente", "Vigente, con cambios sin publicar"; texto, no solo color) y su versión vigente con su fecha; "Abrir" o "Crear el convenio", y "Nuevo convenio". Si el DPA no está aceptado, lo avisa con el enlace a su pestaña.
- **Alta** (`NewAgreementPage`): razón social (solo activas y sin convenio; la preelige `?razonSocial=`) y título; `POST /agreements` con `Idempotency-Key`; 409 `DuplicateAgreement` y 404 en el campo de la razón social.
- **Editor** (`AgreementEditorPage`): título y texto Markdown en un `textarea` con botones de formato (título de sección, elemento de lista, negritas) que actúan donde está el cursor; paleta de variables (`variables` de la API) que inserta `{clave}` en el cursor; la lista de secciones obligatorias tal como la API las detectó en el borrador guardado (`draftSections`), con ícono y "Completa"/"Falta" en texto, "Agregar" para poner al final el título con su ancla `{#clave}` y "Empezar con las secciones obligatorias" para un borrador vacío; "Guardar borrador" (`POST /agreements/{id}/versions` con `If-Match` = `etag` leído e `Idempotency-Key`), que refresca la lista con la respuesta; vista previa en un marco de celular con un renderizador propio (`markdown.ts`: títulos, párrafos, listas, negritas, bloques de código y variables; lo demás se muestra como texto; sin dependencias nuevas ni HTML) y la tabla de versiones publicadas (número, fecha, cambio sustancial, estado y los primeros 12 dígitos del SHA-256, con el completo en su `title` y en la página de la versión).
- **Publicar** (`POST /agreements/{id}/publish` con `If-Match` e `Idempotency-Key`): deshabilitado, con el motivo en texto ligado por `aria-describedby`, mientras haya cambios sin guardar, no haya borrador guardado, falte una sección obligatoria del borrador guardado (NRM-015) o el borrador guardado use una variable que la API todavía no llena. Desde la segunda versión pregunta "¿Es un cambio sustancial?" con la ayuda "Todas las personas tendrán que aceptarlo de nuevo." (PRV-007), sin respuesta preseleccionada, y manda la respuesta como `isSubstantial` (`true` = sustancial, `false` = menor). 412 → "otra persona cambió el convenio"; 422 `AgreementSectionsMissing` y 409 `InvalidStateTransition` vuelven a leer el convenio; 422 `TemplateVariableUnavailable` y 400 `isSubstantial` se dicen en su lugar.
- **Versión** (`AgreementVersionPage`): estado, fecha, si fue sustancial, el SHA-256 completo y el texto exacto publicado (`GET /agreements/{id}/versions/{versionId}`), de solo lectura.
- **DPA** (`DpaPage`, pestaña "Contrato de encargo" junto a "Convenios"): versión, SHA-256 y texto del contrato vigente (`GET /dpa`); sin aceptar, el formulario con nombre y cargo de quien firma y la confirmación de lectura, que manda `POST /dpa/accept` con la versión y el hash leídos y su `Idempotency-Key`; aceptado, quién, con qué cargo y cuándo. 409 `DpaContentMismatch` (el texto cambió) y 409 `InvalidStateTransition` (otra persona lo aceptó a la vez) ofrecen volver a cargarlo.
- **Aviso `DpaNotAccepted`** (`DpaNotice.tsx`): el alta de un trabajador (`NewPersonPage`), el reingreso (`EmploymentMovePage`) y la impresión de invitaciones (`InvitationSheetsPage`), los únicos comandos que la API rechaza con 409 `DpaNotAccepted` (20c), dicen por qué no se guardó nada y llevan a la pestaña del DPA a quien tiene `Agreement.Manage`; a quien no, le dicen que lo pida a una persona administradora.

### Decisiones y `SUPUESTO:`

Cada `SUPUESTO` se lleva también como `PREGUNTA ABIERTA` en el PR.

- `SUPUESTO:` **Las fechas se muestran en la hora de la Ciudad de México** (`REFERENCE_ZONE`), y la columna lo dice. El convenio es de la razón social, no de un centro, y la sesión no trae zona. ¿Basta, o las fechas del convenio deben mostrarse en otra zona (la del centro principal de la razón social, una preferencia del tenant)?
- `SUPUESTO:` **La primera versión no pregunta**: dice que todas las personas tendrán que aceptarla y manda `isSubstantial: true`, porque la API la trata como sustancial con cualquier valor. ¿Debe preguntarse también en la primera versión aunque la respuesta no cambie nada?
- `SUPUESTO:` **"Publicar" exige guardar antes.** Se publica el borrador guardado, el mismo cuya lista de secciones vio la persona, y la lista viene siempre de la API (`draftSections`), sin una segunda detección en el cliente que pudiera discrepar; mientras hay cambios, la lista avisa que es la del borrador guardado. ¿Se prefiere una lista que cambie al escribir, con el riesgo de que difiera de la de la API?
- `SUPUESTO:` **Ante un 412 el texto de la persona se queda en el editor**: "Cargar lo guardado" vuelve a leer el convenio (su `etag` nuevo) sin tocar el texto, y la persona guarda encima o descarta sus cambios. No hay comparación lado a lado. ¿Hace falta mostrar qué cambió la otra persona?
- `SUPUESTO:` **Las variables que la API todavía no llena no se insertan**: se listan aparte ("Todavía no disponibles"), un texto que las usa se guarda pero no se publica (el botón lo dice, como el 422 `TemplateVariableUnavailable`), y la vista previa las muestra entre corchetes con su descripción. Hoy solo `{razon_social}` está disponible. ¿Se ocultan del todo hasta que haya valor, o se mantienen visibles para que la persona sepa que llegarán?
- `SUPUESTO:` **"Empezar con las secciones obligatorias" escribe solo los títulos con su ancla**, nunca texto de relleno: una sección cuenta solo con texto debajo (NRM-015 pide su contenido), y el texto legal es del tenant y de su abogado (PA-02). ¿Debe ofrecerse una plantilla de texto de ejemplo marcada "pendiente de revisión legal", como la del DPA?
- `SUPUESTO:` **El DPA vive en una pestaña de la entrada de UX-097**, "Convenio y contrato de encargo", porque 09 §3.5 no le da pantalla propia y su aceptación es del administrador, como el convenio; cuando llegue el aviso de privacidad (20i-3) la entrada puede pasar a "Convenio y aviso de privacidad" (el nombre de 09). ¿Se prefiere una entrada propia para el DPA, o dentro de "Privacidad: ARCO y retención" (UX-099)?
- `SUPUESTO:` **Aceptar el DPA pide confirmar la lectura** ("Leí el contrato completo y lo acepto en nombre de mi organización.") además de nombre y cargo; la API no lo exige. ¿Se conserva, o basta con el botón "Aceptar el contrato"?
- `SUPUESTO:` **La página de una versión** (texto exacto y SHA-256 completo) no la pide UX-097 de forma explícita; se agrega porque la tabla solo muestra el inicio del hash y RF-ADM-013 pide que lo publicado sea verificable. ¿Debe ofrecer además la descarga del texto?
- `SUPUESTO:` **Retirar una versión no se ofrece en la web.** 07 tiene `POST /agreements/{id}/retire`, pero UX-097 no lo menciona y retirar deja a todos sin convenio vigente (`NoAgreement`). ¿Se agrega en 20i-2 con su confirmación, o se deja solo en la API?
- `SUPUESTO:` **El aviso `DpaNotAccepted` solo aparece donde la API lo devuelve** (alta, reingreso, impresión de invitaciones) y, como aviso pendiente, en la lista de convenios; el paso del convenio en el asistente (UX-090) sigue sin enlazar. ¿Debe el asistente, o la página de Personas, avisar antes de intentar un alta?

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| UX-097 (la entrada de Configuración y sus rutas solo con `Agreement.Manage`) | `Agreements.test.tsx`: `offers the agreement and the data processing agreement to whoever manages them (Agreement.Manage)`, `never shows them, nor their screens, to whoever does not`; `App.test.tsx`: `lists every screen of the settings to the administrator, in the order of 09 §3.5` |
| RF-ADM-013 (la lista por razón social, el alta con `Idempotency-Key` y su 409, el borrador con `If-Match` e `Idempotency-Key`, la primera publicación) | `RF_ADM_013_lists_each_employer_with_its_agreement_its_state_and_its_version_in_force`, `RF_ADM_013_creates_the_agreement_of_the_employer_chosen_with_its_Idempotency_Key_and_opens_its_editor`, `says in its field that the employer already has an agreement`, `RF_ADM_013_saves_the_draft_with_the_ETag_read_as_If_Match_and_its_Idempotency_Key`, `sends nothing without a title or a text`, `keeps the text of the person when someone else saved first (412) and reads the agreement again on request`, `inserts a variable where the cursor is, shows its value in the preview, and offers none that cannot be filled`, `formats the text with headings, lists and bold`, `RF_ADM_013_publishes_the_first_version_as_substantial_with_If_Match_and_its_Idempotency_Key`; `agreement.test.ts` (11, variables, edición y Markdown de la vista previa) |
| NRM-015 (la lista de secciones de la API, con su estado en texto; "Publicar" deshabilitado hasta completarla y con cambios sin guardar; el 422 de la API) | `NRM_015_shows_each_mandatory_section_as_the_api_detected_it_with_its_state_in_words`, `NRM_015_keeps_Publicar_disabled_until_the_saved_draft_has_every_section_and_while_there_are_unsaved_changes`, `starts an empty draft with the headings of the mandatory sections and adds a missing one at the end`, `says what the API found missing and reads the agreement again`, `never publishes a saved draft that uses a variable that cannot be filled yet` |
| NRM-014 (cada versión con su número, fecha y hash; el texto exacto de una versión) | `NRM_014_lists_each_version_with_its_number_date_whether_substantial_and_the_start_of_its_hash` |
| PRV-007 (la pregunta de cambio sustancial, sin respuesta preseleccionada, y `isSubstantial` con la respuesta) | `PRV_007_asks_whether_a_later_version_is_a_substantial_change_and_sends_the_answer` (2 casos) |
| PRV-001 (la aceptación del DPA con versión, hash, firmante e `Idempotency-Key`; aceptado; `DpaContentMismatch`; el aviso `DpaNotAccepted` en la lista, el alta, el reingreso y la impresión de invitaciones) | `PRV_001_shows_the_contract_and_accepts_it_with_its_version_its_hash_and_who_signs_with_an_Idempotency_Key`, `shows who accepted the version in force, and offers no form`, `says that the contract changed while it was read (DpaContentMismatch) and reads it again`, `PRV_001_says_that_the_data_processing_agreement_is_not_accepted_and_leads_to_it`; `People.test.tsx`: `PRV_001_says_that_no_worker_is_registered_until_the_data_processing_agreement_is_accepted_and_who_accepts_it`, `PRV_001_issues_no_invitation_until_the_data_processing_agreement_is_accepted_and_leads_whoever_accepts_it_there`; `PersonRecord.test.tsx`: `PRV_001_says_that_no_rehire_is_registered_until_the_data_processing_agreement_is_accepted` |
| RF-ADM-014 (aviso de privacidad y consentimientos) | Fuera de 20i-1: llega con la parte de 20i del aviso de privacidad, que reutiliza el renderizador (`markdown.ts`, `Markdown.tsx`) |

### Cambios a docs propuestos (PR de documentación aparte)

- 09 §3.5 y UX-097: el contrato de encargo (PRV-001) como pestaña de "Convenio y aviso de privacidad", y la página de solo lectura de una versión publicada.
- 09 UX-097: "Publicar" exige guardar antes y la lista de secciones es la del borrador guardado que calcula la API; la primera versión no pregunta si es sustancial.
- 07 `POST /agreements/{id}/publish`: documentar el cuerpo `isSubstantial` (obligatorio desde la segunda versión; en la primera se ignora porque siempre es sustancial), que hoy solo describen el código (`PublishAgreementDraft`) y el cliente generado.

## 12. Avance y aceptación en papel en la web (parte 20i-2)

UX-097 en la web de administración, la segunda parte de 20i: el avance de la aceptación del convenio de una razón social (RF-ADM-013 CA1, RN-168) y la aceptación en papel, CCT o reglamento que registra RH (RN-189, RN-161), sobre los endpoints de 20d-2 y 20g, sin cambios en el backend, en el contrato ni en el cliente generado. El aviso de privacidad (20e) llega en 20i-3. La parte agrega:

- **Ruta del avance** `/configuracion/convenio/:agreementId/avance` (`AgreementProgressPage`, `App.tsx`) con `RequirePermission` de `Agreement.View`, el permiso real de `GET /agreements/{id}/acceptance-progress` (`AgreementEndpoints`, `PermissionMatrix`: RH y AUD en su alcance, ADM en todo el tenant). Se llega desde el editor del convenio ("Ver el avance de la aceptación", junto a "Volver a los convenios") y desde la fila de cada convenio en la lista ("Avance"), ambos visibles con `Agreement.View`. El enlace "Volver al convenio" solo aparece con `Agreement.Manage`. La entrada de Configuración sigue con `Agreement.Manage` (ver el `SUPUESTO`).
- **Avance** (`GET /agreements/{id}/acceptance-progress`): la razón social (`GET /employers/{id}`, `Organization.View`), la versión vigente con su número, su fecha (hora de la Ciudad de México) y su SHA-256 completo, o "No hay una versión vigente: nadie tiene una versión por aceptar."; el "% aceptado" de UX-097 (`accepted / workers`, redondeado hacia abajo) con "n de m personas no tienen nada por aceptar" y los cinco contadores de `totals` (personas, aceptaron, sin convenio aceptado, deben aceptar de nuevo, rechazaron), que no dependen del filtro; sin nadie al alcance, "Nadie a tu alcance tiene hoy una relación laboral vigente con esta razón social.". La lista (`DataTable`) va por número de empleado, como la da la API, con el nombre ("Sin nombre" si la estructura no lo da), el estado en ícono y texto ("Sin convenio aceptado", la palabra de 09 §2.5; "Aceptó"; "Debe aceptar de nuevo"; "Rechazó"; uno desconocido, como lo nombra la API), la versión aceptada y la versión por aceptar ("Ninguna" si no hay). Un filtro "Estado" manda `status` (uno de los cuatro de RN-168, o ninguno); las páginas son de 200 (`limit`, como Personas) con "Ver más", que manda el `cursor` de la página anterior con el mismo filtro. Al cambiar el filtro, los totales se quedan en pantalla mientras la lista se vuelve a leer. Un convenio que no existe (404) lo dice; otro error ofrece reintentar con su código de soporte.
- **Registrar la aceptación** (`RecordAcceptance.tsx`, `POST /employees/{employeeId}/agreement-acceptances` con `Idempotency-Key`): con `Agreement.RecordAcceptance` (RH en su alcance y ADM; el auditor no ve la columna), cada fila cuya versión por aceptar es la vigente (sin convenio aceptado, debe aceptar de nuevo o rechazó) tiene "Registrar aceptación". Abre un panel arriba de la lista, que toma el foco, con la persona ("Ana Ruiz Pérez (número 1001)"), la versión vigente con su fecha y su SHA-256, y el formulario: "Medio de la aceptación" (`channel`: "Papel firmado" `Paper`, "Cláusula del contrato colectivo (CCT)" `Cct`, "Reglamento interior de trabajo" `InternalRegulation`; sin opción preseleccionada), "Referencia" (`externalReference`: obligatoria, una línea de hasta 200 caracteres ya recortada y en NFC, como la guarda la API; se manda sin espacios en los extremos) y la confirmación explícita "Confirmo que el documento que respalda la aceptación es de la versión N del convenio.". `versionId` y `contentSha256` son los de la versión vigente que mostró el avance, guardados al abrir el panel. El panel dice que la aceptación cuenta desde que se registra, que queda la evidencia (quién, cuándo, versión, huella, IP) encadenada en el registro de la persona y no se puede deshacer, y que el documento escaneado llegará con la carga de archivos. Sin medio, sin referencia o sin confirmar no se manda nada (resumen de errores y cada error junto a su campo, ligado con `aria-describedby`). Al registrar, el panel se cierra, un mensaje dice qué se registró ("…de la versión 2 (Papel firmado) el 08/12/2026 a las 11:42, hora de la Ciudad de México", con la hora del servidor de `recordedAt`) y el avance se vuelve a leer.
- **Errores del registro:** 404 (la persona fuera del alcance o la versión ya no existe), 409 `InvalidStateTransition` (la versión ya no es la pendiente, no hay nada pendiente o la persona ya no tiene relación laboral vigente con la razón social) y 409 `AgreementContentMismatch` (la huella no es la de la versión) dicen que no se registró nada, cierran el formulario y vuelven a leer el avance; 400 pone el mensaje de `channel` o `externalReference` en su campo (con el foco) y el resto (`versionId`, `contentSha256`) arriba de los botones; 403 dice que el rol no puede registrar esa aceptación; cualquier otro error muestra el código de soporte y conserva lo escrito, y reintentar con lo mismo manda la misma `Idempotency-Key`, para que la API repita su respuesta en lugar de registrar dos veces.
- **Sin datos personales en URL ni en registros:** la ruta lleva solo el id opaco del convenio; el trabajador del panel vive en el estado de la página (nunca en la ruta ni en la consulta); la referencia viaja solo en el cuerpo del `POST`; nada se escribe en la consola.

### Decisiones y `SUPUESTO:`

Cada `SUPUESTO` se lleva también como `PREGUNTA ABIERTA` en el PR.

- `SUPUESTO:` **La entrada de Configuración sigue con `Agreement.Manage`, y RH llega al avance por su enlace.** La ruta del avance pide `Agreement.View` y el registro `Agreement.RecordAcceptance`, como la API, pero el id del convenio solo lo da la lista de convenios (`GET /agreements`, `Agreement.Manage`, "ADM" en 07) y UX-097 es de TenantAdmin (09). Una entrada con `Agreement.View` llevaría a RH a una lista que la API le niega (403). ¿Se da a RH una entrada propia, ya sea porque `GET /agreements` acepte `Agreement.View` (cambio de backend y de 07) o con el "avance de aceptación del convenio por razón social" de la pestaña Activación de UX-077?
- `SUPUESTO:` **El registro en papel vive en el avance, no en la ficha de la persona.** UX-078 lo pone también en "Documentos y consentimientos", pero la ficha no sabe qué versión tiene pendiente la persona (no hay una lectura del estado del convenio de un trabajador para RH), y el avance da la versión vigente con su id y su huella. ¿Se agrega a la ficha cuando exista esa lectura?
- `SUPUESTO:` **Una persona a la vez, sin lote.** UX-097 dice "por persona o lote", pero el endpoint registra a una persona, y cada registro es un acto con su propia referencia y su evidencia encadenada. ¿Hace falta el lote (un endpoint de lote, o varios registros con una sola confirmación y la misma referencia)?
- `SUPUESTO:` **Se manda la huella de la versión vigente que muestra el avance, y RH confirma con una casilla que el documento es de esa versión.** La web no puede leer la huella impresa en un papel; el número, la fecha y la huella completa están a la vista en el panel. ¿Debe RH capturar la huella impresa en el papel (cuando el PDF la imprima, 20f-1) para que la API la compare?
- `SUPUESTO:` **"Registrar aceptación" solo aparece cuando la versión por aceptar de la fila es la vigente.** Tras publicar, la proyección sigue la publicación un momento después (20d-2): una fila que todavía nombra la versión anterior dice "Se está actualizando; vuelve a cargar en un momento." en lugar de ofrecer un registro que la API rechazaría. Quien rechazó en la app también puede quedar registrado en papel, porque la API lo permite (el rechazo no es terminal). ¿Debe pedirse una confirmación adicional cuando la persona rechazó el convenio en la app?
- `SUPUESTO:` **La versión del panel es la vigente al abrirlo.** Si se publica otra mientras el panel está abierto, no cambia bajo la persona (su confirmación nombra una versión): la API rechaza el registro con 409 y el avance se vuelve a leer. ¿Basta, o el panel debe avisar en cuanto el avance traiga otra versión vigente?
- `SUPUESTO:` **El avance no dice por qué medio aceptó cada persona** (app, portal, papel, CCT o reglamento): la respuesta de 20d-2 trae solo el estado y los números de versión. ¿Se agrega el canal de la última aceptación a la respuesta del avance (cambio de contrato)?
- `SUPUESTO:` **"% aceptado" cuenta solo a quien no tiene nada por aceptar (`Accepted`), redondeado hacia abajo**, para no mostrar 100 % mientras falte alguien; quien debe aceptar de nuevo una versión sustancial no cuenta, aunque sus registros sigan ligados a la versión que aceptó. ¿Debe contarse aparte, o como aceptado, a quien tiene vigente una versión anterior?
- `SUPUESTO:` **Sin documento escaneado:** el registro lleva solo la referencia en texto (20g, decisión `PA-019-2` aplicada a este caso) y el panel lo dice. ¿Basta la referencia en texto hasta que lleguen los adjuntos (BLK-F2-010, 9f-2)?
- `SUPUESTO:` **"Rechazó" usa el estado `danger` (ícono y texto, como "Rechazada" en 09 §2.5)**, y "Sin convenio aceptado" y "Debe aceptar de nuevo" el estado `incomplete`. No aceptar no impide registrar la jornada (D15), y la introducción del avance lo dice. ¿Se prefiere un estado menos alarmante para el rechazo?

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| UX-097 (el avance desde el editor y la lista; la ruta con `Agreement.View`; RH ve y registra; el auditor solo ve; sin `Agreement.View`, "Sin acceso" y ninguna lectura; la entrada de Configuración sigue con `Agreement.Manage`) | `AgreementProgress.test.tsx`: `RF_ADM_013_CA1_leads_from_the_editor_and_the_list_of_the_agreements_to_the_progress`, `offers the progress of each agreement from its row of the list`, `opens the progress to HR, with Agreement.View, and the way to register with Agreement.RecordAcceptance, but no way to the editor`, `keeps the entry of the settings for whoever lists the agreements (Agreement.Manage)`, `shows the progress to the auditor without the way to register an acceptance`, `never shows it, nor reads it, to whoever does not hold Agreement.View` |
| RF-ADM-013 CA1, RN-168 (el % aceptado, los totales y el estado de cada persona en texto; sin versión vigente; sin nadie al alcance; la fila que sigue una versión anterior; 404; páginas con `cursor` y el mismo filtro; filtro `status` con los totales de todos; filtro sin resultados) | `RF_ADM_013_CA1_shows_the_share_accepted_the_totals_and_the_standing_of_each_worker`, `says that there is nothing to accept without a version in force, and offers no registration`, `says that nobody is within reach when the employer has no worker today`, `offers no registration while the row still follows an older version (the projection a moment after a publication)`, `says that the agreement does not exist (404)`, `reads the next page with its cursor and the same filter`, `filters the list by a standing with the status of the API and keeps the totals of everyone`, `says when nobody is in the standing chosen`; `progress.test.ts`: `RF_ADM_013_CA1_counts_as_accepted_only_whoever_has_nothing_pending_rounded_down` y las rutas, estados y canales |
| RN-189, RN-161 (el registro en papel de la versión pendiente con su `versionId`, su `contentSha256` y su `Idempotency-Key`, sin `If-Match`; la cláusula del CCT con la referencia recortada; nada sin medio, referencia y confirmación, ni al cancelar; 404, 409 `InvalidStateTransition` y 409 `AgreementContentMismatch` vuelven a leer el avance; 400 en su campo; 403; la misma llave al reintentar; ningún nombre ni referencia en una URL) | `RN_189_registers_on_paper_the_version_pending_with_its_hash_and_an_Idempotency_Key_and_reads_the_progress_again`, `registers a clause of the collective contract with its reference without the spaces at its ends`, `sends nothing until the channel, the reference and the confirmation are given, and nothing when cancelled`, `says that nothing was recorded for %s and reads the progress again` (3 casos), `says in its field what the API refused (400) and the rest above the buttons`, `says that the role cannot register it (403)`, `sends the same Idempotency-Key again when the first answer failed, so the API repeats it instead of registering twice`; `progress.test.ts`: `RN_189_offers_a_registration_only_of_the_version_pending_when_it_is_the_one_in_force`, `RN_189_keeps_a_reference_of_one_line_of_up_to_200_characters_once_trimmed` |
| PRV-007 (versión sustancial pendiente) | Se muestra como "Debe aceptar de nuevo" con la versión aceptada y la pendiente (`RF_ADM_013_CA1_shows_the_share_accepted_the_totals_and_the_standing_of_each_worker`); la pregunta al publicar es de 20i-1 |
| RF-ADM-014 (aviso de privacidad) | Fuera de 20i-2: llega con 20i-3 |

### Cambios a docs propuestos (PR de documentación aparte)

- 09 UX-097 ("Avance"): el registro es por persona (sin lote mientras no exista un endpoint de lote), con la referencia en texto hasta que lleguen los adjuntos, y la aceptación cuenta desde que se registra; "Enviar recordatorio" es de BLK-F1-021.
- 09 §3.5 y UX-077/UX-097: quién entra al avance desde el menú (hoy solo el administrador, que lista los convenios; RH y el auditor por su enlace).
- 07 §3 API-Admin-Policies: si se decide, el canal de la última aceptación en `GET /agreements/{id}/acceptance-progress`, y `GET /agreements` con `Agreement.View`.
