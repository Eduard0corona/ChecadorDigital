# BLK-F1-010 — Geocercas, ubicación y referencia local

> **Estado (6-dic-2026):** completo. Las partes 10a-1, 10a-2, 10b-1, 10b-2, 10b-3, 10c-1, 10c-2, 10c-3, 10d-1, 10d-2, 10e, 10f-1, 10f-2, 10g-1, 10g-2, 10g-3 y 10h-1 están en `main` (Eduard0corona/ChecadorDigital#206, Eduard0corona/ChecadorDigital#207, Eduard0corona/ChecadorDigital#208, Eduard0corona/ChecadorDigital#209, Eduard0corona/ChecadorDigital#211, Eduard0corona/ChecadorDigital#212, Eduard0corona/ChecadorDigital#213, Eduard0corona/ChecadorDigital#214, Eduard0corona/ChecadorDigital#215, Eduard0corona/ChecadorDigital#216, Eduard0corona/ChecadorDigital#217, Eduard0corona/ChecadorDigital#218, Eduard0corona/ChecadorDigital#219, Eduard0corona/ChecadorDigital#220, Eduard0corona/ChecadorDigital#222, Eduard0corona/ChecadorDigital#223 y Eduard0corona/ChecadorDigital#224); la parte 10h-2 es este PR y cierra el bloque (§18).
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-009. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-009.
>
> El bloque (10 BLK-F1-010) evalúa en el servidor dónde marca un trabajador: geocercas versionadas por centro (círculo de 50 a 2,000 m o polígono de hasta 50 vértices) con la regla de RN-142, ubicación libre, la referencia legible del municipio sin salir de México y el mapa del editor (ADR-022). Se entrega en partes, cada una en su PR:
>
> 1. **10a**: el núcleo puro, sin tablas ni rutas, en dos PR:
>    - **10a-1** (§1): la geometría de Organización. Distancia sobre el elipsoide, UTM, formas válidas, RN-142, los dos redondeos de D34 y varias geocercas por centro (ADR-IMP-006);
>    - **10a-2** (§2): la lectura de ubicación en TimeTracking. Su forma (07 `LocationEvidence`), el compromiso `locationCommitment` (05 §5.3), los detectores `MockLocationDetected`, `LowLocationAccuracy` y `ApproximateLocationOnly`, y la ubicación libre.
> 2. **10b**: las geocercas en la API, en tres PR:
>    - **10b-1** (§3): `org.Geofence` y `org.GeofenceVersion` (con `geography` y GeoJSON), su alta, su nueva versión, su desactivación y su historial, con reautenticación y auditoría con antes y después (RF-ADM-004);
>    - **10b-2** (§4): "simular marcaje en este punto" (`POST /geofences/evaluate`), la consulta de Organización para el marcaje (`EvaluateGeofencesAsync`), y `max_accuracy_m` y `margin_m` en la política del marcaje;
>    - **10b-3** (§5): el aviso de RF-ADM-003 CA2 al guardar una regla que pide geocerca en un centro que no tiene. La web lo muestra en 10g.
> 3. **10c**: la referencia local, en tres PR:
>    - **10c-1** (§6): la zona sugerida por municipio. Los 31 municipios cuya zona no es la de su entidad, con su fuente, en la sugerencia de la API y de la web;
>    - **10c-2** (§7): `plat.Municipality` (06 ENT-Municipality) con su `Boundary`, el localizador local por coordenadas (municipio, entidad y zona), el municipio de un centro por sus coordenadas y una prueba de que geocodificar no hace ninguna llamada de red;
>    - **10c-3** (§8): la carga mensual del Marco Geoestadístico del INEGI desde nuestro Blob, el acceso del Worker en Bicep y la guía de operación.
> 4. **10d**: la ubicación en el marcaje, en dos PR:
>    - **10d-1** (§9): el sobre acepta `evidence.location`; `time.PunchLocation` cifrada, con sal y `RetainUntilUtc` a 90 días; `locationCommitment` en la cadena; ubicación libre; zona de captura por municipio (RN-001);
>    - **10d-2** (§10): el evaluador de geocercas en el marcaje: `GeofenceResult`, la distancia a 100 m en `Punch` y en la cadena, y la distancia a 10 m en `PunchLocation` (D34).
> 5. **10e** (§11): `/me/punch-context` con la ubicación que pide la regla y las geocercas vigentes en GeoJSON.
> 6. **10f**: el mapa (ADR-022), en dos PR:
>    - **10f-1** (§12): el mapa base PMTiles servido por la API por rangos desde nuestro Blob de Mexico Central, con las fuentes y los íconos de su estilo, y la guía de operación para publicarlo;
>    - **10f-2** (§13): `@jornada/map` (MapLibre GL JS) con su editor de geocercas con Terra Draw (ADR-IMP-007) y la CSP del mapa.
> 7. **10g**: UX-092, las zonas de un centro en la web, en tres PR:
>    - **10g-1** (§14): la lista y el mapa de las zonas de un centro, su alta y su cambio dibujándola en el mapa o escribiendo sus coordenadas (el editor sin mapa de WCAG 2.5.7), y su desactivación; registra RF-ADM-004 en el gate TST-090 (§4);
>    - **10g-2** (§15): el historial de versiones de una zona y «simular registro aquí», en el mapa o por coordenadas;
>    - **10g-3** (§16): el punto del centro en el mapa o por coordenadas (con su municipio, §7) y el aviso de RF-ADM-003 CA2 al guardar una regla.
> 8. **10h**: el portal `/mi` y el cierre, en dos PR:
>    - **10h-1** (§17): la lectura de ubicación del navegador al registrar en `/mi`, solo cuando la regla del día la pide, con su explicación previa y el aviso de RF-VER-001 CA3;
>    - **10h-2** (este PR; §18): la E2E con geolocalización y axe, TST-097 (el mapa sin terceros), la referencia del municipio en las respuestas del marcaje y el cierre del bloque.

## Decisiones del bloque

Valen para todas las partes; cada una se aplica en la parte que la usa.

- **El resultado del servidor manda.** La app evalúa sin conexión solo para la UX (05 §7.2, RF-VER-002 CA3).
- **Nunca se descarta un marcaje por su ubicación** (D18). `Outside` e `Indeterminate` lo dejan "en revisión".
- **Las coordenadas son datos personales** (PRV-015). Ningún `ToString`, log, excepción ni mensaje de validación las imprime.
- **Los umbrales salen de la política** (`P.Verification.max_accuracy_m` y `margin_m`, 03 §12.3), nunca de constantes.

## 1. La geometría de las geocercas (parte 10a-1)

Funciones puras e `internal` en `Organization/Domain/Geofences/`, sin EF, ASP.NET ni reloj. Siguen la forma de `Domain/Network` (el método web + IP): la parte 10b-2 las expone con una consulta.

- **`Geodesic`**: la distancia sobre el elipsoide WGS84 con la fórmula inversa de Vincenty, a menos de un milímetro de GeographicLib. Para dos puntos casi antípodas, donde no converge, usa el círculo máximo sobre la esfera media. `GeoCoordinate` nunca imprime sus grados.
- **`UtmZone`**: la proyección transversa de Mercator con la serie de Krüger hasta `n⁶` (Karney 2011), a menos de un milímetro de PROJ, también en la zona vecina. Va escrita aquí: ProjNet es LGPL-2.1, que no está en la lista de 05 §3.4.1.
- **`GeofenceShapes`**: construye un círculo o un polígono, o dice por qué no se puede, campo por campo y en español, sin repetir los grados:
  - **círculo:** de 50 a 2,000 m;
  - **polígono:** de 3 a 50 vértices distintos, simple y con área. Puede repetir el primer vértice al final, como GeoJSON. Se guarda en sentido antihorario;
  - **todo punto:** dentro de México, con a lo más seis decimales;
  - **extensión:** cada vértice a menos de 10 km del centro de los vértices.
- **`EdgeDistance`**: la distancia con signo al borde (negativa dentro). En un círculo, la distancia al centro menos el radio. En un polígono:
  - el plano de su zona dice si lo cubre y cuál es el punto más cercano del borde (NetTopologySuite);
  - los metros salen del elipsoide;
  - una lectura a más de 1,000 km mide hasta el vértice más cercano.
- **`GeofenceRule`**: RN-142 tal cual. `Inside` si `a ≤ A` y `s ≤ a + M`, o si `s + a ≤ 0`; si no, `Indeterminate` si `a > A`; si no, `Outside`. Todo límite cuenta como dentro.
- **`GeofenceDistances`**: los dos redondeos de D34, a 10 m y a 100 m, los dos desde la distancia medida.
- **`GeofenceEvaluation`**: las versiones de las geocercas de un centro, vigentes a la hora confiable (`ValidFrom ≤ t < ValidTo`), contra una lectura. Da el veredicto, la versión y las dos distancias.
- **Dependencia nueva:** NetTopologySuite 2.6.0 (BSD-3-Clause, sin dependencias en `netstandard2.1`, publicada el 12-mar-2025), justificada en `Directory.Packages.props`. Es la versión que pide el proveedor espacial de EF Core 10, que usará la parte 10b-1.

**Decisiones y supuestos de la parte** (ADR-IMP-006):

- Las distancias se miden sobre el elipsoide, no con la *haversine* que nombra 05 §7.2. La esfera se equivoca hasta 0.5 %, unos 9 m a 2 km, casi un paso del redondeo a 10 m que ve quien revisa. Va como propuesta de cambio a docs y como pregunta abierta.
- `SUPUESTO:` una mitad se redondea alejándose de cero: 250 m son 300 m al paso de 100 m. En el marcaje, un resultado `Inside` guarda 0 m. La distancia a 10 m del revisor es la que la lectura quedó fuera del borde: un `Inside` por la precisión o el margen (`0 < s ≤ a + M`) la muestra.
- `SUPUESTO:` varias geocercas de un centro (RF-ADM-004) se combinan así:
  - dentro de cualquiera es dentro, y se nombra aquella en la que la lectura está más adentro;
  - fuera de todas, se nombra la más cercana, con su veredicto y su distancia;
  - un empate se resuelve con el `VersionId` menor;
  - sin versión vigente, el resultado es `Indeterminate` sin versión.
- `SUPUESTO:` un polígono cabe en 10 km alrededor del centro de sus vértices.
- `SUPUESTO:` la zona UTM de un polígono es la de la longitud media de sus vértices.

**Trazabilidad:**

| ID | Prueba |
|---|---|
| RN-142 (cada fila y sus límites) | `GeofenceRuleTests` › `RN_142_for_a_geofence` |
| RF-VER-002 CA1, CA2 y CP-32 (de punta a punta) | `GeofenceRuleTests` › `RF_VER_002_CA1_inside_the_building`, `RF_VER_002_CA2_outside_by_250_m`, `CP_32_outside_by_2850_m` |
| RF-VER-002 CA3 y RF-ADM-004 CA2 (la versión vigente a la hora confiable) | `GeofenceRuleTests` › `RF_VER_002_CA3_the_version_in_force_at_the_trusted_time` |
| RF-ADM-004 (varias por centro) | `GeofenceRuleTests` › los de dentro, fuera, empate y sin versión |
| D34 y TST-083 (unitaria: 263 m → 260 y 300) | `GeofenceRuleTests` › `D34_both_roundings_come_from_the_distance_as_measured` |
| D34 (un `Inside` por la precisión guarda 0 m; el revisor ve los 60 m fuera del borde) | `GeofenceRuleTests` › `D34_inside_by_its_accuracy_keeps_0_m_in_the_punch_and_the_distance_outside_the_edge_for_the_reviewer` |
| RF-ADM-004 CA1 y RF-VER-002 (formas) | `GeofenceShapesTests` |
| 05 §7.2 (distancia geodésica, UTM de la zona) | `GeodesicTests`, `UtmZoneTests`, `EdgeDistanceTests` |

Las referencias de las pruebas salen de GeographicLib 2.0 (`Geodesic.WGS84`) y de PROJ 9 (pyproj 3.7.1, `+proj=tmerc` con los parámetros de UTM). Se calcularon una vez, fuera del repositorio.

**Cambios a docs propuestos:**

- 05 §7.2: "círculo por distancia geodésica (haversine)" → "círculo por distancia geodésica sobre el elipsoide WGS84 (Vincenty)". Y "polígono por punto-en-polígono en proyección local (UTM de la zona)" → agregar "y distancia al punto más cercano del borde, medida sobre el elipsoide".
- 06 ENT-GeofenceVersion: la CK de `RadiusM` de ≥ 30 a `BETWEEN 50 AND 2000`, como RF-VER-002.
- 03 RN-142 o 05 §7.2: cómo se combinan varias geocercas de un centro y cómo se redondea una mitad (ADR-IMP-006).

**Preguntas abiertas:**

- ¿Elipsoide (lo implementado) o *haversine*, como dice 05 §7.2? Cambiar es una línea: `Geodesic.GreatCircleM` ya existe.

## 2. La lectura de ubicación (parte 10a-2)

Funciones puras e `internal` en `TimeTracking/Domain/`. La parte 10d-1 las conecta al sobre del marcaje y a `time.PunchLocation`.

- **`LocationReading`**: la lectura de 07 `LocationEvidence`, o los campos que no la siguen, en su orden:
  - `lat` y `lon` por sus patrones y dentro del globo;
  - `accuracyM` de 0 a 100,000;
  - `fixAt` como un `Instant` de 07, en UTC con milisegundos: el texto debe ser el que el patrón vuelve a escribir (así no pasa un año con signo, `-2027-…`, que NodaTime sí leería) y su año va de 2 a 9998, como la hora del sobre (MINOR de Eduard0corona/ChecadorDigital#207, corregido en 10b-1);
  - `mocked` y `approximate`.

  Conserva el texto de los grados tal como lo escribió el teléfono. Su `ToString` no los muestra. Una lectura mal formada es un sobre mal formado (`MalformedEnvelope`), que se rechaza antes de que exista el marcaje.
- **El compromiso** (05 §5.3, ADR-004): `HMAC-SHA256(sal de 32 bytes, "lat={lat}|lon={lon}|acc={accuracyM}|fix={fixAt}")`. El mismo texto es el que cifrará `CoordinatesCipher` (06), así que el verificador lo recalcula mientras existan la sal y el cifrado.
- **Los detectores** (RN-143), en `SyncDetectors`:
  - `MockLocationDetected` (High) si el teléfono dice que la ubicación es simulada;
  - `LowLocationAccuracy` (Low) si la precisión supera `max_accuracy_m` (el límite cuenta como preciso);
  - `ApproximateLocationOnly` (Low) si la persona solo permitió la ubicación aproximada.

  Las heurísticas del servidor (precisión 0 o constante, coordenadas repetidas) llegan con BLK-F1-018.
- **`FreeLocation`** (RN-142 "Ubicación libre"): con lectura, `Pass`, por gruesa que sea; sin lectura (permiso denegado), `Fail`. El marcaje se registra "en revisión", nunca se descarta (D18).

**Supuestos de la parte:**

- `SUPUESTO:` el `fix` del mensaje lleva los milisegundos de 07 `Instant` (`2027-01-15T15:01:55.000Z`). Es la única forma que 07 acepta y la de la cadena. El ejemplo de 05 §5.3 la escribe sin ellos.
- `SUPUESTO:` una lectura simulada con ubicación libre pasa el método. Su señal High manda el marcaje a revisión (RF-VER-003 CA2).

**Trazabilidad:**

| ID | Prueba |
|---|---|
| 07 `LocationEvidence` (forma, límites y rechazos) | `LocationReadingTests` |
| 05 §5.3 (`locationCommitment`, vector contra `hmac` de Python) | `LocationReadingTests` › `The_commitment_is_the_HMAC_of_the_message_with_the_salt` |
| TST-061 (unitaria) y RF-VER-003 CA2 | `LocationReadingTests` › `TST_061_a_simulated_location_is_high_and_sends_the_punch_to_review`, `RF_VER_003_CA2_a_simulated_free_location_passes_and_goes_to_review` |
| RF-VER-001 CA2 | `LocationReadingTests` › `RF_VER_001_CA2_a_reading_coarser_than_the_threshold_is_low_accuracy` |
| RN-142 "Ubicación libre" | `LocationReadingTests` › `RN_142_a_free_location_passes_with_any_reading_and_fails_without_one` |

**Cambios a docs propuestos:**

- 05 §5.3: el ejemplo de `locationCommitment` con milisegundos, `fix=2027-01-15T15:01:55.000Z`, como 07 `Instant`.

## 3. Las geocercas en la API (parte 10b-1)

Las tablas, los cinco endpoints de 07 API-Geofences y su bitácora. Usa las formas de 10a-1 (`GeofenceShapes`); la evaluación en el marcaje llega en 10d-2.

- **`org.Geofence`** (06 ENT-Geofence, `Mutable`): el centro, el nombre, el estado y la `RowVersion` que serializa una versión nueva y la desactivación (`If-Match`). Índice único filtrado `(TenantId, WorkSiteId, Name)` sobre las activas.
- **`org.GeofenceVersion`** (06 ENT-GeofenceVersion, `ContentImmutable`): solo `ValidToUtc` se escribe, una vez, cuando llega la versión siguiente o la desactivación. Un `UPDATE` de cualquier otra columna lo niega la base (TST-004 y la prueba de CA2).
  - El círculo guarda su centro con los grados tal como llegaron (`decimal(9,6)`) y su radio; el polígono, su anillo cerrado y antihorario.
  - `Area` es `geography` SRID 4326 con índice espacial (`SIX_GeofenceVersion_Area`, `GEOGRAPHY_AUTO_GRID`), para las consultas administrativas de 06.
  - `GeoJson` es el `Feature` de RFC 7946 que descargará la app (10e): un `Point` con `radiusM` para el círculo, o el `Polygon`.
  - Una sola versión abierta por geocerca (índice único filtrado `ValidToUtc IS NULL`); el cierre y la apertura van en el mismo `SaveChanges`, como los valores de política (BLK-F1-005).
- **Endpoints** (`/api/v1`, etiqueta `API-Geofences`):
  - `GET /work-sites/{workSiteId}/geofences`: las geocercas del centro por nombre, con su versión vigente; filtro `status`, `limit` y `cursor` como el resto de Estructura. `Geofence.View` (HR, ADM, AUD, DEV, SUP).
  - `POST /work-sites/{workSiteId}/geofences`: alta con `Idempotency-Key`; 201 con `Location` y `ETag`.
  - `PUT /geofences/{geofenceId}`: con `If-Match`. Un cambio de forma cierra la versión vigente en ese instante y abre la nueva (RF-ADM-004 CA2).
  - `POST /geofences/{geofenceId}/deactivate`: con `If-Match`; cierra la versión vigente. Nunca se elimina.
  - `GET /geofences/{geofenceId}/versions`: el historial, la más reciente primero, paginado.

  Las escrituras piden `Geofence.Manage` (HR, ADM), una autenticación de los últimos 10 minutos (SEC-024) y el alcance del autor sobre el centro (SEC-028).
- **La bitácora** (SEC-045): `GeofenceCreated`, `GeofenceChanged` y `GeofenceDeactivated` en `compl.AuditEntry`, con el nombre y el estado de la fila y, en `version`, la versión antes y después: su id, su forma, el centro y el radio o los vértices (latitud primero, como texto) y su periodo. La cadena de la bitácora la verifica `AuditChainVerifier`.
- **TST-050**: las cinco operaciones en `OperationFixtures` (aislamiento entre tenants y matriz de roles).
- **Cliente:** `packages/api-client` regenerado con Orval (`api-geofences`); la web lo usa en 10g.

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` un nombre repetido entre las geocercas activas de un centro es 409 `DuplicateGeofenceName`, como `DuplicateWorkSiteCode`. 07 no nombra el código; va como propuesta de cambio a docs.
- `SUPUESTO:` el `Area` de un círculo es su centro. SQL Server no tiene círculo geodésico, y el centro con `RadiusM` es el círculo exacto; el evaluador de 10a-1 mide sobre el elipsoide. Un `BufferWithTolerance` sería un polígono aproximado y se confundiría con la forma real.
- `SUPUESTO:` las lecturas no se filtran por alcance, igual que los centros de trabajo (BLK-F1-002): quien tiene `Geofence.View` ve las geocercas de cualquier centro del tenant. Las escrituras sí piden el alcance.
- `SUPUESTO:` una geocerca desactivada no toma versiones (409 `ReferenceInactive`): una zona que vuelve es una geocerca nueva, y su nombre queda libre al desactivarla.
- `SUPUESTO:` cambiar solo el nombre no crea versión: el nombre vive en la geocerca, y un marcaje guarda la versión de la forma con la que se evaluó.
- `SUPUESTO:` un `PUT` con el mismo nombre y la misma forma no escribe nada y responde la geocerca como está, sin importar el `If-Match` (RFC 9110 §13.1.1). Desactivar una inactiva también responde sin escribir. Los grados se comparan como números: `25.68660` es `25.6866`.
- `SUPUESTO:` la CK de la base es la de 06 (`RadiusM >= 30`), y la API exige de 50 a 2,000 m (RF-VER-002). La propuesta de 10a-1 de llevar la CK a `BETWEEN 50 AND 2000` sigue en pie.
- `SUPUESTO:` los grados de una geocerca no son datos personales: son el lugar de un centro de trabajo, no de una persona. Por eso la bitácora los guarda, a diferencia de la ubicación del marcaje (PRV-015).
- `SUPUESTO:` las dos lecturas las hacen los roles de `Geofence.View` en la matriz de permisos (HR, ADM, AUD, DEV, SUP), que es lo que TST-050 compara con `x-roles`. 07 nombra menos: "HR, ADM, DEV (R)" para la lista y "HR, ADM, AUD" para el historial. Va como propuesta de cambio a docs.

**Trazabilidad:**

| ID | Prueba |
|---|---|
| RF-ADM-004 CA1 (un círculo y un polígono de 8 vértices en un centro, en la base con su `geography` y su índice espacial) | `GeofenceEndpointsTests` › `RF_ADM_004_CA1_human_resources_draw_a_circle_and_a_polygon_of_8_vertices_on_a_work_site_and_see_them_on_it`; `GeofenceRulesTests` › `RF_ADM_004_CA1_a_polygon_of_8_vertices_given_clockwise_is_kept_counter_clockwise_and_closed_in_the_area_and_the_GeoJSON` |
| RF-ADM-004 CA2 (un radio nuevo es una versión nueva y la anterior se conserva con su periodo; la versión no se edita) | `GeofenceEndpointsTests` › `RF_ADM_004_CA2_a_new_radius_is_a_new_version_and_the_one_before_is_kept_with_its_period` |
| RF-ADM-004 (desactivar, rechazos por campo, nombre y centro; CK de la base) | `GeofenceEndpointsTests` › `RF_ADM_004_a_geofence_is_deactivated_…`, `RF_ADM_004_a_geofence_is_refused_…`; `GeofenceRulesTests` › `A_draft_that_is_not_a_valid_shape_says_why_on_its_field_without_repeating_a_degree` |
| SEC-045 (quién, cuándo, la versión antes y después, y su hash encadenado) | `GeofenceEndpointsTests` › `SEC_045_each_change_of_a_geofence_is_in_the_audit_log_…`; `GeofenceRulesTests` › `SEC_045_the_audit_log_keeps_…` (dos) |
| SEC-024 (reautenticación para escribir, no para leer) | `GeofenceEndpointsTests` › `SEC_024_changing_a_geofence_needs_an_authentication_of_the_last_ten_minutes_and_reading_them_does_not` |
| SEC-028 (el alcance sobre el centro) | `GeofenceEndpointsTests` › `SEC_028_human_resources_of_one_work_site_draw_its_geofences_and_not_those_of_another` |
| SEC-003 (otro tenant) | `GeofenceEndpointsTests` › `SEC_003_the_geofences_of_another_tenant_are_neither_listed_changed_deactivated_nor_shown_with_their_versions`, y TST-050 |
| TST-050 (aislamiento y `x-roles` de las cinco operaciones) | `OperationFixtures` (Geofences_List, Geofences_Create, Geofences_Update, Geofences_Deactivate, Geofences_Versions) |

**Cambios a docs propuestos:**

- 07 API-Geofences: el código 409 `DuplicateGeofenceName`, el 409 `ReferenceInactive` de una geocerca o un centro inactivos, y los roles de las dos lecturas como `Geofence.View` de la matriz (HR, ADM, AUD, DEV, SUP).
- 06 ENT-GeofenceVersion: `Area` de un círculo es su centro; el índice único filtrado de la versión abierta.

## 4. Simular un marcaje y la consulta del marcaje (parte 10b-2)

Lo que un marcaje en un punto obtendría de las geocercas de su centro, dicho igual para quien lo simula y para el marcaje (10d-2).

- **`GeofenceChecks`** (Organización): lee las versiones vigentes en el instante (`ValidFrom ≤ t < ValidTo`) de las geocercas del centro, también las de una geocerca desactivada después de ese instante, reconstruye su forma (`GeofenceRules.ShapeOf`: el círculo desde su centro y radio, el polígono desde el anillo de su GeoJSON) y aplica `GeofenceEvaluation` de 10a-1. Una versión guardada que ya no es una forma válida es una falla del almacén, nunca un veredicto.
- **`IOrganizationQueries.EvaluateGeofencesAsync`** (contrato del módulo): el centro, el instante confiable, la lectura (`GeofenceReading`) y los dos umbrales. Responde `GeofenceOutcome`: `Inside`, `Outside` o `Indeterminate`, la geocerca y la versión, la distancia fuera del borde a 10 m y a 100 m (las dos 0 dentro), como pide D34. Sin versión vigente, o con un centro que no es del tenant, `Indeterminate` sin versión.
  - `GeofenceReading` no muestra los grados en `ToString` ni en sus excepciones (PRV-015): los de un trabajador son datos personales.
- **`PunchPolicies`** lleva `MaxAccuracyM` y `MarginM` (`Verification.max_accuracy_m` y `margin_m`, RN-220), leídos con las otras claves del marcaje en la misma consulta. 10d los usa para el detector `LowLocationAccuracy` y la geocerca.
- **`POST /geofences/evaluate`** (07 API-Geofences, `Geofence.Manage`: HR, ADM): `{workSiteId, lat, lon, accuracyM, at?}` → `{result, geofenceId, geofenceName, versionId, distanceM, at, maxAccuracyM, marginM}`. `distanceM` es la de 10 m, la que ve quien revisa ("Fuera, a 250 m del borde", UX-092). Solo calcula: sin `Idempotency-Key`, sin reautenticación y sin bitácora.
- **TST-050**: `Geofences_Evaluate` en `OperationFixtures`. **Cliente:** regenerado (`useGeofencesEvaluate`); la web lo usa en 10g.

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` una simulación es de un punto, no de un trabajador, así que sus umbrales son los del centro, si no los de la organización, si no los de 03 §12.3 (RN-220 sin los niveles de un trabajador: razón social, equipo, grupo y persona). La respuesta dice cuáles usó.
- `SUPUESTO:` los umbrales son los del día del instante en la zona del centro, como el marcaje (RN-222).
- `SUPUESTO:` la simulación no se filtra por alcance, igual que las lecturas de geocercas (§3): no escribe nada. Pide `Geofence.Manage`, como dice 07.
- `SUPUESTO:` el punto de una simulación puede estar fuera de México y tener cualquier número de decimales: es un clic en el mapa, no una forma que se guarda. Solo se valida que esté en el globo. La precisión va de 0 a 100,000 m, como 07 `LocationEvidence`.
- `SUPUESTO:` el contrato de la consulta recibe la precisión en metros enteros, como `GeofenceRule` de 10a-1. Cómo se convierte la de la lectura del teléfono lo decide 10d-2.
- La lectura de versiones se amplía 1 ms a cada lado, porque SQL Server puede redondear el parámetro a sus milisegundos; el periodo exacto lo decide la evaluación en memoria.
- De la revisión de la parte 10b-1 (MINOR de Eduard0corona/ChecadorDigital#208, corregidos aquí):
  - RF-ADM-004 sale de `tools/gates/implemented-rf.txt` hasta tener las pruebas de sus dos CA: verlo en el mapa del centro (10g) y que un marcaje conserve el resultado de la versión de su momento (10d-2). Es el precedente de RF-MAR-017.
  - La prueba de la bitácora (SEC-045) afirma el "cuándo": cada entrada, por el reloj de la API, entre el primer cambio y el último y en su orden, y la del cambio de radio en el inicio de su versión nueva.
  - El recorrido de las CK de `org.GeofenceVersion` prueba también el índice único de la versión abierta (`UQ_GeofenceVersion_TenantId_GeofenceId_Open`).
  - `LocationReadingTests` prueba que se aceptan los años 0002 y 9998 de `fixAt`, no solo que se rechazan 0001 y 9999.

**Trazabilidad:**

| ID | Prueba |
|---|---|
| RF-ADM-004 "simular marcaje en este punto" (dentro, fuera por cuánto, lectura gruesa, sin geocerca) | `GeofenceEndpointsTests` › `RF_ADM_004_simulating_a_punch_says_inside_or_outside_by_how_much_with_the_version_in_force_at_the_instant` |
| RF-ADM-004 CA2 y RF-VER-002 CA3 (la versión de su momento, también la de una geocerca ya desactivada) | ídem |
| RN-142 con `max_accuracy_m` y `margin_m` del centro y de la organización, en la fecha del instante | `GeofenceEndpointsTests` › `RF_ADM_004_a_simulation_uses_the_thresholds_of_the_work_site_else_of_the_organization_on_the_date_of_its_instant` |
| D34 (las dos distancias en la consulta del marcaje) | `GeofenceEndpointsTests` › el primero, contra `IOrganizationQueries` |
| Rechazos, 404 de otro tenant (SEC-003) y roles (SEC-029) | `GeofenceEndpointsTests` › `RF_ADM_004_a_simulation_is_refused_with_the_reason_of_each_field_and_only_who_draws_geofences_simulates`, y TST-050 |
| PRV-015 (la lectura no muestra sus grados) | `GeofenceSimulationTests` › `PRV_015_a_reading_never_shows_its_degrees_nor_repeats_a_value_out_of_range` |
| Reconstrucción de una versión guardada | `GeofenceSimulationTests` › los de círculo, polígono y versión inválida |
| `PunchPolicies` con los dos umbrales (RN-220) | `PunchPolicyValuesTests`, `StructureEndpointsTests` › `PunchPolicies` |

**Cambios a docs propuestos:**

- 07 API-Geofences: la respuesta de `POST /geofences/evaluate` (`result`, `geofenceId`, `geofenceName`, `versionId`, `distanceM` a 10 m y 0 dentro, `at`, `maxAccuracyM`, `marginM`) y de qué nivel salen sus umbrales.

## 5. El aviso de una regla que pide la zona (parte 10b-3)

RF-ADM-003 CA2: "Dado un centro sin geocerca y una regla que la exige, entonces se advierte al guardar la regla". UX-096 lo pone entre las validaciones de la pestaña Verificación ("regla que exige zona en un centro sin geocerca → advertencia").

- **Cuándo una regla exige la zona** (`RuleGeofenceWarnings.AsksForGeofence`): nombra `Geofence` en alguna modalidad del día, por defecto o para algún tipo de marcaje, sola o como una opción de su grupo ("QR o geocerca" también la pide). `FreeLocation` no necesita geocerca.
- **A qué centros llega** un valor de `Verification.rule_id`: los de los trabajadores a quienes aplica, como los cuenta `POST /policies/impact` (RN-220: solo donde gana; un valor más específico los saca de su alcance), más el centro mismo cuando el valor es de ese nivel. `PolicyPlacements.Named` sale del cálculo del impacto para que los dos lo compartan.
- **Las dos respuestas que avisan**, con `warnings`: `[{code: "WorkSiteWithoutGeofence", workSiteId, workSiteName, message}]`, por nombre del centro.
  - `PUT /policies/Verification/rule_id`: los centros activos que alcanza el valor guardado y no tienen una geocerca activa. También al repetir el último valor. Las otras claves responden `warnings: []`.
  - `POST` y `PUT /verification-rules`: en el `PUT`, los centros a los que llegan hoy, o desde su primer día, los valores que nombran la regla. Una regla nueva responde `warnings: []`: nada la nombra todavía.
- **Avisa y guarda.** Un marcaje en un centro sin geocerca no tiene con qué compararse: el método da `Indeterminate` y el marcaje queda en revisión salvo que pase otro método de su grupo (RN-142, D18). El mensaje lo dice con el nombre del centro, que es configuración y no un dato personal.
- Las lecturas (`GET /verification-rules`, `GET /policies`) no llevan `warnings`: el campo se omite cuando es nulo.

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` el aviso va en la respuesta del guardado, sin pedir que se acepte (a diferencia de `acceptLegalWarning`): CA2 dice "se advierte", no "se bloquea", y un centro puede recibir su geocerca después.
- `SUPUESTO:` un valor vigente hoy se evalúa hoy y uno que empieza después, en su primer día. Un centro sin trabajadores solo avisa cuando su propio nivel nombra la regla: el valor de la organización no "llega" a un centro vacío hasta que alguien trabaja ahí.
- `SUPUESTO:` un centro tiene geocerca cuando alguna de sus geocercas está activa: una geocerca activa siempre tiene una versión abierta (§3). Los centros inactivos no avisan.
- `SUPUESTO:` el aviso vive en Organización junto a la regla y sus valores. No cambia el marcaje ni la regla por defecto de la plataforma.
- RF-ADM-003 entra a `tools/gates/implemented-rf.txt`: su CA1 (la zona `America/Hermosillo` sugerida por un domicilio de Sonora) tiene pruebas desde BLK-F1-002, y con CA2 quedan cubiertos los dos. La referencia local de 10c afina la sugerencia por municipio y por coordenadas sin cambiar ese criterio.

**Trazabilidad:**

| ID | Prueba |
|---|---|
| RF-ADM-003 CA2 (al asignar la regla a la organización y a un centro, al guardarla, solo donde gana, el centro vacío de su nivel, la geocerca desactivada y las lecturas sin aviso) | `StructureEndpointsTests` › `RF_ADM_003_CA2_saving_or_assigning_a_rule_that_asks_for_the_zone_warns_about_each_work_site_it_reaches_without_an_active_geofence` |
| RF-ADM-003 CA2 (qué reglas exigen la zona) | `RuleGeofenceWarningsTests` › `RF_ADM_003_CA2_a_rule_asks_for_a_geofence_when_some_mode_names_it`, `RF_ADM_003_CA2_the_geofence_of_any_mode_counts_on_site_remote_or_in_the_field` |
| RF-ADM-012 CA1 (el impacto sigue igual con `Named` compartido) | `StructureEndpointsTests` › `PolicyImpact` |

**MINOR de la revisión de 10b-2** (Eduard0corona/ChecadorDigital#209):

- `at` de la simulación solo acepta los años 2 a 9998, como `fixAt`: en los extremos, la lectura de las versiones (con 1 ms de holgura, como `DateTime`) y la fecha del día (`DateOnly`) fallaban con 500 en lugar del `400` con el campo `at` (`GeofenceSimulationTests`).
- La consulta del marcaje con un centro de otro tenant que sí tiene una geocerca vigente: su tenant la ve (`Inside`) y este recibe `Indeterminate` sin versión, solo por los filtros del tenant y RLS (SEC-003).
- Los umbrales por la fecha en la zona del centro: el 1-dic a las 03:00 UTC todavía es el 30-nov en Monterrey, y a las 06:00 ya es el 1-dic.
- La versión esperada de cada centro sale de su alta, no de la misma respuesta.

**Cambios a docs propuestos:**

- 07 API-Admin-Policies: `warnings` (`WorkSiteWithoutGeofence`) en las respuestas de `PUT /policies/{policy}/{key}` para `Verification.rule_id` y de `POST`/`PUT /verification-rules`.
- 02 RF-ADM-003 CA2: que el aviso también sale al asignar la regla a un nivel, no solo al guardar su texto.

## 6. La zona sugerida por municipio (parte 10c-1)

RF-ADM-003 pide la "zona IANA (sugerida por ubicación y editable)". Desde BLK-F1-002 la API sugiere la zona de casi toda la entidad. 31 municipios tienen otra, y un centro en Ciudad Juárez quedaba en `America/Chihuahua`, una hora corrido la mitad del año.

- **Las excepciones** (`MexicoTimeZones.Exceptions`, en SharedKernel desde 10c-3), por su clave del INEGI. Son los municipios que la base de zonas horarias 2026f (archivo `northamerica`) nombra para cada zona, con su fuente:
  - `America/Matamoros`: 11 de Coahuila, Anáhuac en Nuevo León y 10 de Tamaulipas. Fuente: DOF del 28-oct-2022, Ley del Sistema de Horario.
  - `America/Ciudad_Juarez`: Janos, Ascensión, Juárez, Guadalupe y Praxedis G. Guerrero. Fuente: la reforma de la Gaceta Parlamentaria del 24-nov-2022, vigente desde el 30-nov-2022.
  - `America/Ojinaga`: Coyame del Sotol, Ojinaga y Manuel Benavides. Fuente: la misma reforma.
  - `America/Bahia_Banderas`: Bahía de Banderas, en Nayarit. Fuente: DOF del 31-ene-2015.

  Las claves se cotejaron con el catálogo de municipios del Marco Geoestadístico.
- **La sugerencia** (`MexicoTimeZones.Suggest(stateCode, municipalityCode)`):
  - sin zona capturada, el `POST` y el `PUT /work-sites` guardan la del municipio cuando es una excepción, y la de la entidad en otro caso, también sin municipio;
  - un municipio de otra entidad no cuenta, aunque la validación ya lo rechaza;
  - la zona que se captura siempre manda.
- **La web** dice cuál será: "La sugerida por el municipio: …" cuando el municipio que guarda la API tiene zona propia, y "La sugerida por la entidad: …" en otro caso. Con la misma tabla (`municipalityZone`), como ya lo hacía con la de las entidades. El municipio todavía no está en la pantalla: llega con el mapa (10g).

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` mientras `plat.Municipality` no tenga la zona de cada municipio (10c-2), esta tabla es la fuente de la sugerencia por municipio. Es un dato geográfico de la base de zonas horarias, no un parámetro legal (AI-01 §4, invariante 7). Al actualizar la base de zonas (`TzdbValidation`), se revisa contra su archivo `northamerica`.
- `SUPUESTO:` las coordenadas todavía no sugieren nada. Lo harán con el localizador de 10c-2, que da el municipio de un punto sin salir de la base.

**Trazabilidad:**

| ID | Prueba |
|---|---|
| RF-ADM-003 CA1 (la zona por municipio donde difiere de la entidad) | `MexicoTimeZonesTests` › `RF_ADM_003_CA1_the_municipality_suggests_its_own_zone_where_it_differs_from_its_state`, `Without_a_municipality_of_its_state_the_state_suggests_the_zone`, `Each_municipality_of_another_zone_names_a_zone_of_mexico_that_is_not_the_one_of_its_state` |
| RF-ADM-003 CA1 (en la API: Anáhuac y Juárez) | `StructureEndpointsTests` › `RF_ADM_003_CA1_an_address_in_hermosillo_suggests_america_hermosillo` |
| RF-ADM-003 CA1 (en la web) | `WorkSites.test.tsx` › "in the state %s, the municipality %s suggests %s, as the API does", "suggests the zone of the municipality the API holds where it differs from the state, and the one of the state once the state changes" |

**MINOR de la revisión de 10b-3** (Eduard0corona/ChecadorDigital#211):

- La frontera de fecha de los umbrales se prueba con un centro en `America/Tijuana` (UTC−8 en diciembre): el 1-dic a las 07:00 UTC todavía es el 30-nov allá, y ya es el 1-dic en UTC y en la Ciudad de México. Monterrey tiene el mismo desfase que la Ciudad de México en 2026, así que no distinguía la zona del centro de una zona fija (RN-222).
- El aviso de RF-ADM-003 CA2 se prueba con la geocerca en cada modalidad (`OnSite`, `Remote`, `Field`), por omisión y solo para la salida (`RuleGeofenceWarningsTests`).

**Cambios a docs propuestos:**

- 06 ENT-Municipality: que `TimeZone` sale de la base de zonas horarias (la entidad, o la zona propia de los 31 municipios de §6), no del Marco Geoestadístico, que no la trae.

## 7. Los municipios y el localizador local (parte 10c-2)

05 §7.2 pide la referencia legible "sin enviar coordenadas fuera de México": geocodificación inversa **local** contra los polígonos de los municipios del Marco Geoestadístico, cargados en SQL `geography`.

- **`plat.Municipality`** (06 ENT-Municipality), en Plataforma, sin tenant ni datos personales:
  - columnas: `Code` char(5) PK, `StateCode` char(2), `Name` nvarchar(150), `StateAbbrev` varchar(8), `TimeZone` varchar(64) y `Boundary` `geography`;
  - `CK_Municipality_Code`: cinco dígitos;
  - `CK_Municipality_StateCode`: la entidad son los dos primeros dígitos de la clave, de `01` a `32`;
  - el índice espacial `SIX_Municipality_Boundary` va en la migración, como el de las geocercas (§3), porque EF Core no lo modela.

  `jornada_app_role` solo lee (el worker lo hereda). La carga de 10c-3 agrega sus permisos de escritura con su job (§8). Plataforma toma el proveedor espacial de EF Core, que antes solo usaba Organización.
- **`IMunicipalityLocator.LocateAsync(latitude, longitude)`** (Platform.Contracts) da el municipio que contiene el punto, con `Label` ("Culiacán, Sin.") y su zona, o `null` cuando ninguno lo contiene (el mar, el extranjero o una base vacía).
  - Hace una sola consulta con `STIntersects` sobre el índice. Un punto en el límite de dos municipios cae en el de la clave menor, siempre el mismo.
  - El punto viaja como parámetro de la consulta a la base del tenant, en México. Ningún servicio externo lo recibe.
  - Una coordenada fuera de rango es `ArgumentOutOfRangeException`, que nombra el parámetro y nunca repite su valor (PRV-015).
- **El municipio de un centro** (`WorkSiteRules.MunicipalityAsync`): sin `municipalityCode` capturado, el `POST` y el `PUT /work-sites` guardan el municipio donde caen la latitud y la longitud, si es de la entidad del domicilio. Con él sale la zona (§6), así que la zona se sugiere por ubicación, como pide RF-ADM-003. El municipio capturado manda; un punto de otra entidad, o de ningún municipio cargado, no da ninguno.
- **Cero llamadas HTTP** (10 BLK-F1-010, "Terminado cuando"): la prueba cuenta los eventos de `HttpClient` (`HttpHandlerDiagnosticListener`) solo en el flujo que observa, para que las otras pruebas del proceso no cuenten. Primero comprueba que sí ve una petición que sale, y luego que localizar dos puntos no envía ninguna.

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` el municipio que da el punto se guarda en el centro (`municipalityCode`) y no solo su zona: así la web, que conoce la tabla de zonas (§6), muestra la misma sugerencia que guardará la API, y el municipio queda disponible para la referencia. Cuando el mapa de 10g mueva el punto, la web mandará el municipio vacío para que se busque de nuevo.
- `SUPUESTO:` un punto de otra entidad que la del domicilio no da municipio. El domicilio es lo que RH capturó a mano, y un municipio de otra entidad lo rechazaría la validación.
- `SUPUESTO:` un límite mal orientado en `geography` sería el complemento del municipio y contendría casi todo el planeta. La carga de 10c-3 orienta cada anillo y rechaza los que no cierran; aquí las pruebas siembran los anillos en sentido antihorario.

**Trazabilidad:**

| ID | Prueba |
|---|---|
| RF-VER-003 CA1 (la parte de la referencia: "Culiacán, Sin." en `America/Mazatlan`) | `MunicipalityLocatorTests` › `A_point_is_in_the_municipality_whose_boundary_holds_it_with_its_reference_and_its_zone` |
| 10 BLK-F1-010 (cero llamadas HTTP salientes al geocodificar) | `MunicipalityLocatorTests` › `Locating_a_point_sends_no_HTTP_request_out_of_the_process` |
| PRV-015 (sin coordenadas en los mensajes) y base vacía | `MunicipalityLocatorTests` › `An_empty_base_locates_nothing_and_a_coordinate_out_of_range_is_refused_without_repeating_it` |
| SEC-004 (la Api solo lee) y restricciones de la tabla | `MunicipalityLocatorTests` › `Only_the_owner_writes_the_base_and_its_rows_keep_their_code_and_state_together` |
| RF-ADM-003 CA1 (la zona sugerida por ubicación) | `StructureEndpointsTests` › `RF_ADM_003_CA1_the_coordinates_of_a_work_site_without_a_municipality_suggest_the_municipality_and_its_zone` |

**Cambios a docs propuestos:**

- 06 ENT-Municipality: el nombre del índice espacial (`SIX_Municipality_Boundary`) y las dos restricciones de la clave y la entidad.
- 07 API-Admin-Organization: que `municipalityCode`, si se omite, sale de la latitud y la longitud cuando el punto es de la entidad del domicilio.

## 8. La carga del Marco Geoestadístico (parte 10c-3)

05 §7.2 pide los "polígonos de municipios del Marco Geoestadístico" en SQL, y 05 §13.5 pone los mapas base en el contenedor `basemaps`, que publica operación y que ninguna app escribe. Esta parte llena `plat.Municipality` (§7) desde ahí.

- **`MunicipalitiesJob`** (Plataforma, cola `maintenance`, el día 4 de cada mes a las 04:17 en `America/Mexico_City`). Lee `basemaps/inegi/municipios.geojsons.gz`:
  - el formato es GeoJSON Text Sequences (RFC 8142) en EPSG:4326, comprimido con gzip, con `CVEGEO` y `NOMGEO` del INEGI;
  - reemplaza todas las filas en una transacción, con el login del Worker;
  - la conversión desde el shapefile del INEGI y la subida están en la guía de operación ([docs/operations/marco-geoestadistico.md](../operations/marco-geoestadistico.md)).
- **`MunicipalitiesSchedule`** registra el job al arrancar el Worker. Si la tabla está vacía, lo lanza de inmediato, como `AnonymizerNetworksSchedule` (BLK-F1-007). Sin SQL, el Worker arranca igual y lo registra en el siguiente arranque (log 4344).
- **`MunicipalityFile`** lee un municipio por línea y lo deja como lo espera `geography`:
  - la clave son cinco dígitos de una entidad de `01` a `32`, y no se repite;
  - el nombre es de 1 a 150 caracteres, sin caracteres de control, en NFC;
  - cada posición es una longitud y una latitud de México, en grados. Un archivo que se quedó en los metros de Lambert se rechaza completo;
  - un límite inválido se repara con `GeometryFixer`;
  - el anillo exterior queda en sentido antihorario y cada hueco en sentido horario. Un anillo al revés, como los guarda un shapefile, sería en `geography` el complemento del municipio;
  - de la clave salen la abreviatura de la entidad (`MexicanStates`, del catálogo de claves del INEGI) y la zona (`MexicoTimeZones.Suggest`, §6).
- **`MunicipalityLoadReader`** guarda el SQL revisado de la carga (05 §3.4, regla 5):
  - los municipios van a una tabla temporal de la conexión, con `SqlBulkCopy`, conforme se leen. La memoria guarda una línea a la vez;
  - leído todo el archivo, un `DELETE` y un `INSERT … SELECT … MakeValid()` reemplazan la tabla en una transacción. El localizador ve la base anterior o la nueva, nunca la mitad;
  - antes del `COMMIT`, un límite inválido, vacío o de más de un hemisferio (`EnvelopeAngle() >= 90`) deshace todo, igual que un error de la biblioteca espacial de SQL Server (6522). El motivo solo lleva números y la clave del municipio.
- **Rechazos.** El job rechaza el archivo si pesa más de 512 MB, si su descompresión pasa de 4 GB, si tiene una línea de más de 64 MB, menos de 2,400 municipios o municipios de menos de 32 entidades, o una línea que no es un municipio. Un rechazo:
  - deja la base como estaba;
  - escribe el log de error 4342 con el motivo, que nombra la línea y el límite y nunca un valor del archivo;
  - suma `municipalities.updates` con `status=rejected`, que es la alerta.

  Sin el archivo, la base se queda como estaba: log de advertencia 4343 y `status=missing`. Una falla de Blob Storage o de SQL es una excepción, y Hangfire reintenta.
- **`IBasemapStore`** (Infrastructure) es el contenedor `basemaps`, al que el Worker entra con su identidad (Entra ID; la cuenta no acepta llaves compartidas).
  - `AddJornadaBasemaps` lo registra solo con `Basemaps:ContainerUri`, la misma validación de URI que `Tzdb:ContainerUri`, ahora en `BlobContainerUris`.
  - Sin esa llave (Development, las pruebas), `AddPlatformWorker` no registra el job.
- **SQL:** `jornada_worker_role` recibe `DELETE` e `INSERT` sobre `plat.Municipality` (060_platform.sql). Nadie recibe `UPDATE` ni `ALTER`.
- **Bicep:**
  - el Worker recibe *Storage Blob Data Reader* sobre `basemaps`, que antes solo tenía la Api;
  - solo el Worker recibe `Basemaps__ContainerUri` (`loadsBasemaps`).
- **La tabla de zonas pasa a SharedKernel** (`MexicoTimeZones`, antes `MexicanTimeZones` en Organización): la usan Organización (§6) y la carga, y un módulo no ve los internos de otro (05 §3.3). Sus pruebas también se mudaron (`MexicoTimeZonesTests`).

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` operación publica el archivo ya convertido (GeoJSONSeq en grados), y el Worker no lee el shapefile ni la proyección del INEGI. Así no entra GDAL ni ninguna dependencia nueva, y lo que el Worker valida es simple: una línea, un municipio.
- `SUPUESTO:` los mínimos (2,400 municipios, 32 entidades) detienen un archivo cortado o de una sola entidad. México tiene unos 2,475 municipios; los límites de tamaño dejan de sobra la resolución completa del INEGI.
- `SUPUESTO:` mientras no exista el camino a la red privada ([Arranque de Azure, §7](../operations/azure-bootstrap.md#7-pendiente-acceso-a-la-red-privada)), nadie puede subir el archivo, y la referencia y la zona por ubicación quedan vacías. El marcaje no depende de ellas.

**Trazabilidad:**

| ID | Prueba |
|---|---|
| 05 §7.2 (la carga reemplaza la base y el localizador la lee) | `MunicipalitiesJobTests` › `The_monthly_job_replaces_the_base_with_the_municipalities_of_the_file_and_the_locator_reads_them` |
| 05 §7.2 (un archivo que no es lo que debe se rechaza con la alerta y la base conserva lo que tenía) | `MunicipalitiesJobTests` › `A_file_that_is_not_what_it_should_be_is_rejected_with_the_alert_and_the_base_keeps_what_it_had` |
| Un límite que SQL Server rechaza o de más de un hemisferio deshace la carga | `MunicipalitiesJobTests` › `A_boundary_that_SQL_Server_refuses_or_that_holds_more_than_a_hemisphere_rolls_the_whole_load_back` |
| Sin archivo y con Blob caído | `MunicipalitiesJobTests` › `Without_the_file_the_base_keeps_what_it_had_with_a_warning_and_a_failure_of_Blob_Storage_is_retried_by_Hangfire` |
| SEC-004 (solo el Worker escribe; nadie edita una fila) | `MunicipalitiesJobTests` › `Only_the_worker_writes_the_base_and_the_Api_only_reads_it` |
| El job mensual y la primera carga | `MunicipalitiesJobTests` › `The_worker_schedules_the_monthly_job_and_runs_it_at_once_only_while_the_base_is_empty`, `The_worker_registers_the_load_only_with_the_container_of_the_base_maps` |
| El contenedor de Blob (Azurite) | `BasemapBlobStoreTests` |
| La lectura del archivo (orientación, reparación, formato, límites) | `MunicipalityFileTests`, `MexicanStatesTests` |

**Cambios a docs propuestos:**

- 06 ENT-Municipality: que la carga es mensual desde `basemaps/inegi/municipios.geojsons.gz` (GeoJSONSeq, EPSG:4326) y reemplaza la tabla completa en una transacción; que el Worker tiene `DELETE` e `INSERT`.
- 05 §7.2: el nombre del blob y el formato que publica operación.

## 9. La ubicación en el marcaje (parte 10d-1)

El marcaje web acepta la lectura del navegador y la guarda como piden 05 §5.3 y D34. La geocerca en el marcaje llega con 10d-2.

- **El sobre** (07 `PunchEnvelope.evidence`): la web toma solo `evidence.location` (07 `LocationEvidence`). Un QR, una selfie o una identificación de kiosco en un sobre web se rechazan con 400, como cualquier miembro que la web no toma.
  - `lat`, `lon` y `fixAt` los valida `LocationReading` (§2). El mensaje nombra el campo (`envelope.evidence.location.lat`) y nunca repite el valor (PRV-015).
  - `accuracyM`, `mocked` y `approximate` son obligatorios para el deserializador: si faltaran, se leerían como 0 y `false`, que son valores posibles.
  - La lectura entra al hash del sobre (`EnvelopeSha256`) tal como llegó. La misma llave con otra lectura es `ClientPunchIdConflict` (RN-023 b). Sin ubicación (sin `evidence`, vacía o con `location` nula), el sobre es el de antes, y los hashes ya guardados no cambian.
- **Solo si la regla la pide** (RF-VER-001: "si la regla no exige ubicación, no se pide"; PRV-015). La lectura se usa cuando la regla del día pide `Geofence` o `FreeLocation`. Si no, el camino del marcaje la descarta: no hay fila, ni compromiso, ni señales, ni municipio. Solo el hash del sobre la cubre.
- **`FreeLocationEvaluator`** (RN-142 "Ubicación libre") conecta `FreeLocation` (§2) al marcaje: con lectura, `Pass`; sin lectura, `Fail`, y el marcaje queda "en revisión" (D18).
- **Las señales** (RN-143): con una lectura que se usa, `MockLocationDetected`, `LowLocationAccuracy` (contra `P.Verification.max_accuracy_m` de la política del marcaje) y `ApproximateLocationOnly` (§2) entran a las señales del marcaje y de su entrada.
- **`time.PunchLocation`** (06 ENT-PunchLocation), suprimible (`table-classes.json`: la app solo inserta y lee; solo `jornada_retention_role` borra):
  - `CoordinatesCipher` es el mismo texto del compromiso (`lat=…|lon=…|acc=…|fix=…`), cifrado con `IFieldEncryptor`. El AAD es `tenantId|time.PunchLocation|CoordinatesCipher|punchId`;
  - lleva una sal aleatoria de 32 bytes y la versión de la DEK (`KeyVersion`, la de la cabecera del cifrado, con `EncryptedValues.KeyVersionOf`);
  - guarda la precisión, `IsMocked` e `IsApproximate`;
  - `RetainUntilUtc` es la hora confiable más 90 días (R-GEO por omisión, D34). El job de retención lee el periodo vigente y respeta disputas y *legal hold* cuando llegue con su bloque;
  - `DistanceToGeofenceM` queda nula hasta 10d-2;
  - restricciones de 06 (`CK_PunchLocation_Salt`, `CK_PunchLocation_Accuracy`), más `CK_PunchLocation_DistanceToGeofence` y `CK_PunchLocation_Retention`. Índices: agrupado por `(TenantId, CapturedAtUtc, PunchId)`, el de retención filtrado por `CoordinatesCipher IS NOT NULL`, y la FK a `time.Punch`.
- **`time.Punch`** gana `LocationCommitment` (`HMAC-SHA256(sal, mensaje)`) y `MunicipalityCode`.
  - `CK_Punch_LocationCommitment`: el compromiso solo va en un marcaje canónico.
  - `CK_Punch_MunicipalityCode`: el municipio solo va con una lectura y son cinco dígitos.
- **La cadena**: `locationCommitment` de `PunchRecorded` es el compromiso en base64url sin relleno, como `commentCommitment` e `ipCommitment`. La entrada nunca lleva los grados, y `jornada-verify` la verifica.
- **El municipio y la zona de captura** (RF-VER-003, RN-001): el localizador local de 10c-2 da el municipio donde cae la lectura, sin salir de la base. Con municipio, el marcaje guarda su clave y su zona es la `CaptureTimeZone` (en lugar de la del navegador). Fuera de todo municipio (el mar, el extranjero o la base vacía), se queda la zona del navegador.

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` una lectura que la regla no pidió no se guarda: ni coordenadas, ni compromiso, ni señales. Es la minimización de PRV-015 y RF-VER-001. El navegador de 10e y 10h solo la pedirá cuando la regla la pida.
- `SUPUESTO:` la zona del municipio manda también con una lectura simulada o aproximada (RN-001: "por coordenadas → zona"). Una lectura simulada ya manda el marcaje a revisión. La zona de captura solo cambia la hora local que se muestra; la jornada se calcula con la zona de referencia (RN-002).
- `SUPUESTO:` `KeyVersion` guarda la versión de la DEK; su año va en la cabecera del cifrado (06 §6).

**Trazabilidad:**

| ID | Prueba |
|---|---|
| RF-VER-003, 05 §5.3, D34 (lectura cifrada con sal a 90 días, compromiso en el marcaje y en la cadena) | `StructureEndpointsTests` › `RF_VER_003_a_free_location_keeps_the_reading_encrypted_for_90_days_its_commitment_in_the_chain_and_the_zone_of_its_municipality` |
| RN-001 (zona de captura por coordenadas) y RF-VER-003 (municipio) | la misma prueba (Culiacán → `America/Mazatlan`; el mar → la zona del navegador) |
| TST-061 y RF-VER-001 CA2 (simulada, aproximada y gruesa: en revisión con sus tres señales) | la misma prueba (Bruno) |
| RN-023 b (la misma llave con otra lectura) | la misma prueba |
| RF-VER-001 y PRV-015 (sin lectura si la regla no la pide; una lectura mal formada se rechaza sin repetirla) | `StructureEndpointsTests` › `RF_VER_001_a_rule_that_asks_for_no_location_keeps_no_reading_and_a_malformed_one_is_refused_without_repeating_it` |
| 07 `LocationEvidence` en el sobre, forma canónica, `FreeLocation`, fila y compromiso | `PunchLocationTests` |
| TST-046, D34, 06 ENT-PunchLocation (una fila por marcaje, sal y llave con el cifrado, sus CK y su FK; solo la retención borra) y `CK_Punch_LocationCommitment`/`CK_Punch_MunicipalityCode` | `PunchSchemaTests` › `D34_the_location_of_a_punch_is_one_per_punch_with_its_salt_and_key_and_only_the_retention_deletes_it`, `A_punch_is_wholly_provisional_or_wholly_canonical` |
| TST-049 (`time.PunchLocation` entre las tablas del tenant) | `TenantIsolationTests` |

**Cambios a docs propuestos:**

- 07 `PunchEnvelope` (web): `evidence` opcional, solo con `location`; sin ubicación, el sobre canónico la omite.
- 06 ENT-PunchLocation: `CK_PunchLocation_DistanceToGeofence`, `CK_PunchLocation_Retention` y que `KeyVersion` es la versión de la DEK de la cabecera del cifrado.
- 06 ENT-Punch: `CK_Punch_LocationCommitment` y `CK_Punch_MunicipalityCode`.
- 03 RN-001: que la zona por coordenadas sale del municipio del Marco Geoestadístico, y fuera de todo municipio se usa la del dispositivo.

## 10. La geocerca en el marcaje (parte 10d-2)

El marcaje web evalúa su lectura contra las geocercas de su centro cuando la regla del día pide `Geofence` (RF-VER-002, RN-142, 05 §7.2), con la consulta de Organización de 10b-2 y la lectura de 10d-1.

- **`GeofenceEvaluator`** (05 §7.1 paso 5) pregunta a `IOrganizationQueries.EvaluateGeofencesAsync` por el centro de la adscripción vigente, la hora confiable del marcaje (RF-VER-002 CA3: la versión vigente en ese instante), la lectura y `max_accuracy_m` y `margin_m` de la política del marcaje (RN-220).
  - `Inside` es `Pass`; `Outside` es `Fail`; `Indeterminate` (lectura demasiado gruesa o sin geocerca vigente) es `Indeterminate`. Los dos últimos dejan el marcaje "en revisión" con la categoría `LocationNotVerified` (D18: nunca se rechaza).
  - Sin lectura (el permiso se negó), no hay nada que ubicar: `Indeterminate` sin versión, y no se consulta nada.
- **`time.Punch`** gana `GeofenceResult`, `GeofenceVersionId` y `GeofenceDistanceM` (06 ENT-Punch). La distancia es la de 100 m, 0 dentro: lo que queda de la ubicación cuando se borran las coordenadas (D34).
  - `CK_Punch_GeofenceResult` y `CK_Punch_GeofenceDistance` de 06, esta también con `>= 0`.
  - `CK_Punch_Geofence`: solo un marcaje canónico lleva geocerca; con versión lleva distancia y viceversa, y sin versión solo puede ser `Indeterminate`; un `Inside` guarda 0.
- **`time.PunchLocation.DistanceToGeofenceM`** guarda la distancia a 10 m para quien revisa (05 §7.2, D34). Es la que la lectura quedó fuera del borde, también en un `Inside` por la precisión (§1), y se borra con las coordenadas.
- **`MethodResultsJson`** escribe el elemento del método como 06: `{"m":"Geofence","r":"Outside","distanceM":300,"gv":"…"}`, el resultado de la geocerca con la distancia de 100 m y la versión; sin versión, solo `{"m":"Geofence","r":"Indeterminate"}`. `GET /punches/{id}` lo devuelve como 07 `MethodResult` (`{"method":"Geofence","result":"Inside"}`), que la web ya nombra.
- **La cadena**: `geofence` de `PunchRecorded` es `{result, distanceM, geofenceVersion}` leído de las columnas del marcaje (05 §5.3: la distancia de 100 m, nunca la de 10 m), y `null` cuando la regla no pide el método. `jornada-verify` la verifica.

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` sin lectura, la geocerca es `Indeterminate` sin versión: no se puede decir dónde estaba, igual que `WebIp` sin dirección. La ubicación libre sin lectura, en cambio, falla (§2): pide justo una lectura. Las dos dejan el marcaje "en revisión".
- `SUPUESTO:` el elemento de `Geofence` en `MethodResultsJson` lleva el resultado de la geocerca (`Inside`, `Outside`, `Indeterminate`) en lugar de `Pass`/`Fail`, como el ejemplo de 06 y el de `GET /punches/{id}` en 07. La regla se sigue evaluando con `Pass`/`Fail`/`Indeterminate`.
- `GeofenceVersionId` no es una FK a `org.GeofenceVersion`: cada módulo es dueño de sus tablas (05 §3.3), como `AllowedIpRangeId`.

**Trazabilidad:**

| ID | Prueba |
|---|---|
| RF-VER-002 CA1 (dentro: válido, 0 m) y CA2 (fuera: en revisión, 300 m en la cadena y 250 m para el revisor) | `StructureEndpointsTests` › `RF_VER_002_inside_its_geofence_a_punch_is_valid_and_outside_coarse_or_without_a_reading_it_goes_to_review_with_the_distance_of_D34` |
| D18 (sin lectura: `Indeterminate` sin versión, en revisión) | la misma prueba (Carla) |
| RN-142 y D18 (lectura más gruesa que `max_accuracy_m`: `Indeterminate` con su versión y sus distancias, en revisión con `LowLocationAccuracy`; MINOR de Eduard0corona/ChecadorDigital#216, agregado en 10e) | la misma prueba (Diego); `PunchSchemaTests` › `A_punch_is_wholly_provisional_or_wholly_canonical` (el control que `CK_Punch_Geofence` acepta) |
| D34 y 05 §5.3 (`geofence` en la cadena con la distancia de 100 m; `jornada-verify`) | la misma prueba |
| RN-142 (el método es lo que dicen las geocercas a la hora confiable, con los umbrales de la política) | `PunchGeofenceTests` › `RF_VER_002_the_method_is_what_the_geofences_of_the_work_site_say_of_the_reading_at_the_trusted_time`, `Without_a_reading_the_method_cannot_tell_and_asks_nothing` |
| 06 `MethodResultsJson` y `PunchRecorded.geofence` | `PunchGeofenceTests` › `The_element_of_the_method_names_the_result_the_distance_at_100_m_and_the_version_and_without_a_version_only_the_result`, `D34_the_body_of_PunchRecorded_carries_the_geofence_of_the_punch_with_its_distance_at_100_m` |
| TST-046, 06 ENT-Punch (`CK_Punch_GeofenceResult`, `CK_Punch_GeofenceDistance`, `CK_Punch_Geofence`) | `PunchSchemaTests` › `A_punch_is_wholly_provisional_or_wholly_canonical` |

**Cambios a docs propuestos:**

- 06 ENT-Punch: `CK_Punch_Geofence` (coherencia de resultado, versión y distancia; un `Inside` guarda 0) y `CK_Punch_GeofenceDistance` con `>= 0`.
- 06 ENT-Punch `MethodResultsJson`: el elemento de `Geofence` sin versión es `{"m":"Geofence","r":"Indeterminate"}`, sin `distanceM` ni `gv`.
- 03 RN-142: una geocerca sin lectura es `Indeterminate`.

## 11. La ubicación en el contexto del marcaje (parte 10e)

07 pide que `GET /me/punch-context` traiga "geocercas vigentes (GeoJSON + versión)", para que la app evalúe sin conexión con la versión descargada (05 §6.3, RF-VER-002 CA3). Esta parte agrega la ubicación al contexto:

- **`location`** en `MyPunchContext`:
  - es `null` cuando ningún tipo de marcaje del día lee la ubicación (ni `Geofence` ni `FreeLocation`); entonces el cliente no la pide (PRV-016). También es `null` sin relación laboral vigente;
  - con `FreeLocation` como lo más que pide la regla, trae solo los umbrales de RN-142 del trabajador (`maxAccuracyM`, `marginM`) y ninguna geocerca;
  - con `Geofence` en algún tipo, trae además las geocercas del centro vigentes en ese instante del servidor. Son las mismas que evalúa `POST /punches` (`GeofenceEvaluator`): `ValidFrom ≤ t < ValidTo`, por nombre y luego por versión.
- **Cada geocerca** (`PunchGeofence`) lleva el id, la versión, el nombre, la forma, el `Point` del centro con su radio o el `Polygon` con un anillo cerrado y antihorario, y su vigencia. Es el mismo GeoJSON de `/geofences` (RFC 7946, `[longitud, latitud]`).
- **Organización** agrega `IOrganizationQueries.GetGeofencesInForceAsync(workSite, at)` (`GeofenceChecks.InForceAsync`). Hace la misma lectura con holgura que `EvaluateGeofencesAsync` y después filtra exacto en memoria.
- Los grados son los de las zonas del centro, nunca los de un trabajador. La respuesta no lleva ninguna lectura.
- **Cliente:** `packages/api-client` regenerado (`PunchLocationContext`, `PunchGeofence`, `PunchGeofencePoint`, `PunchGeofencePolygon`). Las pruebas de la web agregan `location: null`. La web la usa en 10h; la app, con BLK-F1-012.

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` 07 no da el esquema del endpoint. La ubicación va en un objeto propio (`location`), con los umbrales y las geocercas juntos, porque la app los necesita juntos para evaluar.
- `SUPUESTO:` el punto y el polígono tienen nombres propios en OpenAPI (`PunchGeofencePoint`, `PunchGeofencePolygon`) con la misma forma que `GeoJsonPoint` y `GeoJsonPolygon` de `/geofences`. Así cada módulo es dueño de sus contratos (05 §3.3) y los esquemas no chocan.
- Un tipo que pide `Geofence` en un centro sin geocercas trae una lista vacía: el marcaje irá a revisión (D18), y el aviso de RF-ADM-003 CA2 (§5) ya lo advierte al guardar la regla.
- **MINOR de Eduard0corona/ChecadorDigital#216 (10d-2):** el `Indeterminate` de una lectura gruesa, el que más se verá con un navegador de escritorio, no tenía prueba. `CK_Punch_Geofence` lo acepta con versión y distancia, y ahora hay un control positivo en `PunchSchemaTests` y un caso de integración (Diego, a 1,500 m de precisión) que revisa la fila, `MethodResultsJson`, `DistanceToGeofenceM`, la cadena y `jornada-verify` (§10).

**Trazabilidad:**

| ID | Prueba |
|---|---|
| RF-VER-002 CA3, 07 `GET /me/punch-context` (las geocercas vigentes con su versión y su GeoJSON; la desactivada y la versión anterior no) | `StructureEndpointsTests` › `RF_VER_002_CA3_the_punch_context_gives_the_geofences_in_force_of_the_work_site_only_when_the_day_reads_the_location` |
| PRV-016 (sin un método que la lea, no hay ubicación que pedir; con `FreeLocation`, los umbrales sin geocercas) | la misma prueba (Bruno y Carla); `PunchContextTests` › `PRV_016_the_location_is_asked_for_when_some_type_of_punch_reads_it_and_the_geofence_wins_over_a_free_reading` |
| GeoJSON de RFC 7946 con la versión y su vigencia | `PunchContextTests` › `RF_VER_002_a_geofence_in_force_is_given_as_the_GeoJSON_of_geofences_with_its_version_and_its_period` |

**Cambios a docs propuestos:**

- 07 `GET /me/punch-context`: el esquema de `location`, con `maxAccuracyM`, `marginM` y `geofences`, cada una con `geofenceId`, `versionId`, `name`, `shape`, `center`, `radiusM`, `polygon`, `validFrom` y `validTo`. Y la regla: es `null` cuando ningún tipo del día lee la ubicación.

## 12. El mapa base servido por la API (parte 10f-1)

ADR-022 (D45) pide un mapa base vectorial PMTiles de México, derivado de OpenStreetMap, en un contenedor privado de Mexico Central y servido por la API por rangos, sin CDN: ningún proveedor de mosaicos ve la zona que alguien consulta, y en el mapa de marcajes o en la revisión de un marcaje esa zona dice dónde estuvo un trabajador (D12). Esta parte sirve los archivos; el componente del mapa llega en 10f-2.

- **`IBasemapStore`** (Infrastructure, la misma de 10c-3) suma dos lecturas:
  - `ReadAsync(name, offset, length)`: un rango del blob, con su tamaño total y su ETag. El servicio de Blob corta el rango en el final del blob; un rango que empieza en el final o después da una lectura sin bytes con el tamaño, para el `416`;
  - `GetInfoAsync(name)`: el tamaño y la ETag, sin leerlo. Solo hace falta para un rango abierto (`bytes=500-`) o un sufijo (`bytes=-500`).
- **Endpoints `/api/v1/map/…`** (Plataforma, grupo API-System):
  - `GET /map/basemap`: el blob `protomaps/mexico.pmtiles`. Un solo rango (`bytes=inicio-fin`, `bytes=inicio-` o `bytes=-n`) de a lo más 16 MiB responde `206` con `Content-Range`, `Accept-Ranges`, la ETag del archivo y `Cache-Control: private, max-age=3600`. Sin `Range`, con varios rangos o con uno mayor: `400 InvalidRange`. Un rango que empieza en el final o después: `416` con `Content-Range: bytes */tamaño`, que el cliente de PMTiles lee para volver a pedir;
  - `GET /map/glyphs/{fontstack}/{range}.pbf`: `protomaps/fonts/{fuente}/{bloque}.pbf`. Una sola fuente (sin comas ni rutas) y un bloque de 256 puntos de código desde un múltiplo de 256, escrito como lo escribe MapLibre;
  - `GET /map/sprites/{file}`: `protomaps/sprites/{nombre}[@2x].json|png`, con el nombre en minúsculas;
  - un nombre que no tiene esa forma es `400 InvalidMapFile` y nunca llega a otro blob del contenedor (los municipios del INEGI); un archivo que operación no publicó, o un entorno sin el contenedor (Development, las pruebas), es `404 BasemapUnavailable`.
- **Api:** registra `AddJornadaBasemaps`. En Bicep, la Api ahora recibe `Basemaps__ContainerUri` (`loadsBasemaps: true`); su rol *Storage Blob Data Reader* en `basemaps` ya existía.
- **Operación:** la guía [Mapa base](../operations/mapa-base.md) dice cómo recortar México de una compilación de Protomaps y publicar el archivo, las fuentes y los íconos, cada trimestre.
- **TST-050:** `Map_GetBasemap`, `Map_GetGlyphs` y `Map_GetSprite` en `OperationFixtures`. **Cliente:** regenerado (`api-system`); la web no lo usa: MapLibre y el protocolo PMTiles piden las URL directamente (10f-2).

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` el mapa se sirve a cualquier persona con sesión (07 §2.3, API-System: todos los roles menos el kiosco), sin un permiso propio. No tiene datos del tenant ni de ningún trabajador (son datos públicos de OpenStreetMap), y todos los usos del MVP lo necesitan: el editor de geocercas (UX-092), el mapa de marcajes (RF-REP-014), la revisión de un marcaje y el historial propio.
- `SUPUESTO:` sin bitácora. Lo que dice SEC-035 de servir con bitácora es para la evidencia (selfies, adjuntos). Registrar qué rangos pidió cada persona guardaría justo la zona que miró, que es lo que ADR-022 evita que vea un tercero.
- La zona consultada viaja en la cabecera `Range`, nunca en la ruta, que es la misma para todo el archivo. La telemetría solo guarda la plantilla de la ruta (`TelemetryTagFilterProcessor`), nunca las cabeceras.
- `SUPUESTO:` un solo rango por solicitud, de a lo más 16 MiB, y nunca el archivo entero (varios GB). El cliente de PMTiles pide su cabecera (16 KiB), sus directorios y sus mosaicos, cada uno muy por debajo. Sin `Range` la API responde `400` en lugar del `200` con todo el archivo que permite RFC 9110.
- El `416` es parte del protocolo de rangos, no un error del dominio: lleva `Content-Range` y no lleva Problem Details.
- `SUPUESTO:` `Cache-Control: private, max-age=3600`. El archivo cambia cada trimestre, y el cliente de PMTiles compara la ETag de cada respuesta: si cambió, vuelve a empezar con el archivo nuevo.
- `SUPUESTO:` la actualización trimestral que ADR-022 llama "un job" es un procedimiento de operación (la guía), como el Marco Geoestadístico (§8). Las apps solo leen el contenedor (*Reader*), y descargar el planeta de Protomaps para recortarlo no cabe en el Worker.
- **MINOR de Eduard0corona/ChecadorDigital#217 (10e), corregidos aquí:**
  - El caso de Diego (§10) decía «en revisión con `LowLocationAccuracy`», pero solo revisaba la categoría, que Bruno (`Outside`) también tiene. Ahora la prueba afirma la señal en el asiento de Diego, `["LowLocationAccuracy"]`, y ninguna en el de Bruno, `[]`. También afirma el resultado de la regla: `Fail`, porque un método que no pudo decir deja su grupo sin un *pass* (RN-141, RN-144).
  - Las geocercas del contexto (§11) solo tenían un centro, así que perder el filtro por el centro de la adscripción no rompía nada. Ahora otro centro del mismo empleador tiene una geocerca activa, «Entrada», cuyo nombre ordena entre las dos de la oficina, y la prueba revisa que nunca llega a Ana (RF-VER-002 CA3).
- **MAJOR de la revisión de esta parte (Eduard0corona/ChecadorDigital#218), corregido aquí:** la prueba de «ningún otro archivo del contenedor» aceptaba un `404`, y todos sus casos daban `404` aunque se quitaran las validaciones: pedían blobs que no existían. Ahora la prueba sube blobs con esos nombres mal formados (`Light.json`, `light.svg`, una lista de fuentes, un bloque que no empieza en un múltiplo de 256), así que solo la validación los detiene, y exige `400 InvalidMapFile` en cada caso. `MapFileNameTests` prueba los nombres de fuente y de íconos (`IsFontName`, `SpriteContentType`), que antes no tenían prueba unitaria.

**Trazabilidad:**

| ID | Prueba |
|---|---|
| ADR-022, D45 (el PMTiles por rangos desde el contenedor propio, con su tamaño y la ETag del archivo; el cambio trimestral cambia la ETag) | `MapEndpointsTests` › `D45_the_archive_PMTiles_is_served_by_ranges_from_the_own_container_with_its_size_and_the_version_of_the_file` |
| ADR-022 §3 (fuentes e íconos del estilo autohospedados; ningún otro blob del contenedor, aunque exista uno con el nombre mal formado) | `MapEndpointsTests` › `D45_the_fonts_and_the_sprites_of_the_style_come_from_the_own_container_and_no_other_file_of_it`; `MapFileNameTests` |
| Un entorno sin el contenedor | `MapEndpointsTests` › `Without_the_container_of_the_base_maps_the_map_is_not_published_yet` |
| RFC 9110 §14 (un rango, abierto, sufijo, cortado en el final, no satisfacible; bloques de glifos) | `ByteRangeTests` |
| Lectura por rangos en el servicio de Blob (Azurite) | `BasemapBlobStoreTests` › `A_range_of_a_blob_is_read_with_the_size_and_the_version_of_the_blob_and_stops_at_its_end` |
| SEC-029, 07 §2.3 (cualquier sesión; sin sesión, 401) | TST-050 (`Map_GetBasemap`, `Map_GetGlyphs`, `Map_GetSprite`) |
| RF-VER-001 CA2, RN-143 (la lectura gruesa lleva `LowLocationAccuracy`; la precisa fuera del borde, ninguna); RN-141 (`Fail`); MINOR de Eduard0corona/ChecadorDigital#217 | `StructureEndpointsTests` › `RF_VER_002_inside_its_geofence_a_punch_is_valid_and_outside_coarse_or_without_a_reading_it_goes_to_review_with_the_distance_of_D34` |
| RF-VER-002 CA3 (solo las geocercas del centro de la adscripción vigente); MINOR de Eduard0corona/ChecadorDigital#217 | `StructureEndpointsTests` › `RF_VER_002_CA3_the_punch_context_gives_the_geofences_in_force_of_the_work_site_only_when_the_day_reads_the_location` |

**Cambios a docs propuestos:**

- 07 API-System: `GET /map/basemap` (un rango, 206, 400 `InvalidRange`, 416 con `Content-Range`, 404 `BasemapUnavailable`), `GET /map/glyphs/{fontstack}/{range}.pbf` y `GET /map/sprites/{file}` (400 `InvalidMapFile`), para cualquier persona con sesión.
- ADR-022 §2: "actualización trimestral del archivo por un job" → "por un procedimiento de operación" (la guía), con la razón de arriba.
- 05 §13.5: el contenedor `basemaps` también tiene el mapa base (`protomaps/`), que la Api lee.

## 13. El mapa en la web (parte 10f-2)

ADR-022 pide un *wrapper* propio, `@jornada/map`, para que las pantallas no toquen MapLibre ni la herramienta de dibujo, y deja la herramienta (Terra Draw o `maplibre-gl-draw`) para este bloque. Esta parte crea el paquete; las pantallas que lo usan llegan en 10g (UX-092) y 10h (el portal `/mi`).

- **`packages/map` (`@jornada/map`):**
  - `basemapStyle(origin, language)`: el estilo `light` de Protomaps (`@protomaps/basemaps`) sobre el archivo de 10f-1 (`pmtiles://{origen}/api/v1/map/basemap`), con las fuentes y los íconos de la API. Todas las URL son del origen propio; las únicas otras son los enlaces de la atribución, que no se piden. Las etiquetas van en el idioma de la persona donde OpenStreetMap lo tiene (`name:es`);
  - `ensureMapRuntime()`: una vez por página, el *worker* de MapLibre como archivo del *build* (`maplibre-gl-worker.mjs?url`, del origen propio) y el protocolo `pmtiles://` (`pmtiles`), que lee el archivo por rangos con `fetch`: la cookie de la sesión viaja porque es el mismo origen, y un GET no lleva X-CSRF;
  - `MapView`: el mapa, creado una vez (`center` y `zoom` son dónde abre), una región con nombre accesible, los controles de MapLibre en español (`map.controls`) y la atribución siempre abierta: «© OpenStreetMap contributors» y Protomaps (ADR-022 §2). Sin el archivo publicado (`404 BasemapUnavailable`) el mapa queda sin calles y lo que se dibuja sigue funcionando;
  - `GeofenceEditor`: una zona a la vez, círculo o polígono, con Terra Draw sobre MapLibre (ADR-IMP-007). Al terminar un dibujo o un ajuste reporta la zona en los términos de la API (`DrawnShape`); al empezar otro dibujo o al borrarla, reporta que no hay zona. No decide si la zona es válida: eso lo responde la API (50 a 2,000 m, hasta 50 vértices, dentro de México). La barra de herramientas usa `aria-pressed` y un aviso `aria-live` dice cómo dibujar con cada una;
  - `shapeOfDrawing`, `drawingOfShape` y `draftOfShape`: de un dibujo de Terra Draw a la zona, de la zona al dibujo (para mostrar una guardada) y de la zona al cuerpo de `POST /work-sites/{id}/geofences` y `PUT /geofences/{id}` (07 `GeofenceDraft`), con seis decimales.
- **CSP:** `worker-src 'self'` explícito en `WebAppHosting.ContentSecurityPolicy` (ADR-022 §3). Antes ya regía por `script-src 'self'`; escrito, nadie lo abre a `blob:` sin verlo. El resto ya cubría el mapa: `connect-src 'self'` (archivo, fuentes e íconos por `fetch`), `img-src 'self' data:` (los íconos de los controles que la hoja de MapLibre trae en línea) y `style-src 'self'` (la hoja va en el *build*; MapLibre pone estilos por el DOM, que la CSP no gobierna).
- **Lint:** `packages/map` entra en las reglas de *hooks* y de accesibilidad (`jsx-a11y`) y en `jornada/no-literal-ui-text`.
- **Dependencias nuevas** (catálogo de `pnpm-workspace.yaml`), todas con licencia de la lista de 05 §3.4.1: `maplibre-gl` 6.19 (BSD-3-Clause), `pmtiles` 4.5 (BSD-3-Clause), `@protomaps/basemaps` 5.7 (BSD-3-Clause), `terra-draw` 1.40 y `terra-draw-maplibre-gl-adapter` 1.5 (MIT). Sus dependencias transitivas son BSD-3-Clause, BSD-2-Clause, MIT, ISC o `MIT OR Apache-2.0`.

**Decisiones y supuestos de la parte:**

- **Terra Draw, no `maplibre-gl-draw`** (ADR-IMP-007): tiene un modo de círculo sobre la esfera (`projection: 'globe'`), un modo de polígono y un modo de selección que mueve la zona, ajusta el radio del círculo y mueve, agrega o borra vértices del polígono, con un adaptador propio de MapLibre. `maplibre-gl-draw` no dibuja círculos.
- **El centro de un círculo dibujado** no lo guarda Terra Draw, solo sus 64 vértices. Es el promedio de sus vectores unitarios llevado a la esfera: Terra Draw pone los vértices a la misma distancia del centro sobre el círculo máximo y con rumbos parejos, así que su promedio cae en el eje del centro. El promedio de los grados no: a 2 km y a la latitud de Monterrey queda unos 15 cm al sur. El radio es la distancia media a los vértices, en metros enteros, que también sigue un círculo ajustado en el modo de selección.
- `SUPUESTO:` un círculo se dibuja sobre la esfera de radio medio (6,371,008.8 m, el de Terra Draw) y la API lo mide sobre el elipsoide (ADR-IMP-006). La diferencia en el radio es de hasta 0.5 %, unos 9 m a 2 km (ADR-IMP-006): el editor muestra lo que se guarda (el centro y el radio), y la regla de RN-142 usa el radio guardado, no el dibujo.
- `SUPUESTO:` sin aviso propio cuando el mapa base no está publicado. El cliente de PMTiles no expone el estado de la respuesta (solo el mensaje `Bad response code: 404`), y la zona se puede dibujar, ajustar y guardar sin calles. El editor alternativo sin mapa de 10g sirve también ahí.
- **Dibujar pide un puntero.** El editor alternativo por coordenadas y radio (UX-092, WCAG 2.5.7) es parte del formulario de 10g, no de este componente.
- **MINOR de Eduard0corona/ChecadorDigital#218 (10f-1):** la guía [Mapa base](../operations/mapa-base.md) decía «los mapas de la web y de la app». La app no muestra mapas en el MVP (D31, ADR-022 §5), así que ahora dice «los mapas de la web», y la verificación usa una sesión de la web.

**Trazabilidad:**

| ID | Prueba |
|---|---|
| ADR-022 §3, D45 (todo del origen propio: archivo, fuentes, íconos; solo los enlaces de la atribución) | `style.test.ts` › *asks for every tile, glyph and icon to the own origin, never to a provider* |
| ADR-022 §2 (atribución de OpenStreetMap siempre visible) | `style.test.ts` › *always credits OpenStreetMap…*; `MapView.test.tsx` › *opens over the base map of the own origin… the attribution always open* |
| ADR-022 §3 (el *worker* del *build*, nunca `blob:`; `worker-src 'self'`) | `runtime.test.ts`; `WebAppTests` › `SEC_044_every_answer_carries_a_strict_content_security_policy_and_is_never_framed` |
| RF-ADM-004, UX-092 (círculo o polígono, una zona a la vez, ajustar, borrar; la zona guardada lista para ajustar) | `GeofenceEditor.test.tsx` |
| 07 `GeofenceDraft` (longitud primero, anillo cerrado, seis decimales; círculo por centro y radio) | `shapes.test.ts` |
| RNF-013 (región con nombre, `aria-pressed`, aviso `aria-live`) | `MapView.test.tsx`, `GeofenceEditor.test.tsx`; axe en la E2E de 10h |

**Cambios a docs propuestos:**

- ADR-022 §1: "Terra Draw (adaptador MapLibre) o `maplibre-gl-draw`; la elección final se toma en BLK-F1-010" → "Terra Draw (adaptador MapLibre)", con la razón de ADR-IMP-007.

## 14. Las zonas de un centro en la web (parte 10g-1)

UX-092 pide en cada centro sus "Zonas para registrar": el mapa con el editor de ADR-022 (círculo de 50 a 2,000 m con control deslizante y campo numérico, y polígono de hasta 50 vértices), varias zonas por centro, la lista con su vigencia, y un editor sin mapa con la latitud, la longitud y el radio, o la tabla de vértices (WCAG 2.5.7 y 2.1.1). Esta parte trae la lista, el mapa, el alta, el cambio y la desactivación. El historial de versiones y «simular registro aquí» llegan en 10g-2 (§15); el punto del centro en el mapa y el aviso de RF-ADM-003 CA2, en 10g-3 (§16).

- **Rutas** (`apps/web`), cargadas con `lazy` al abrirlas. MapLibre y Terra Draw van en un *chunk* propio (unos 312 kB comprimidos) que solo se descarga al abrir las zonas, y el *chunk* principal no los lleva:
  - `/configuracion/centros/{id}/zonas` (`Geofence.View`): la lista;
  - `/configuracion/centros/{id}/zonas/nueva` y `/configuracion/centros/{id}/zonas/{geofenceId}/cambiar` (`Geofence.Manage`): el formulario.
  Las tres piden también `Organization.View`, porque leen el centro: su nombre, su ubicación, su zona horaria y su estado. La lista de centros lleva a cada una con «Zonas».
- **La lista** (`WorkSiteZonesPage`): el mapa del centro con sus zonas activas (`ZonesMap`, todas enmarcadas; sin zonas abre en el centro, y sin ubicación, en todo México con un aviso) y la tabla: nombre, forma en palabras («Círculo de 150 m», «Polígono de 5 vértices»), desde cuándo rige su versión vigente en la zona horaria del centro (RF-MOD-009), estado y acciones. La tabla es el equivalente del mapa sin puntero. Las desactivadas se muestran a pedido. Un centro inactivo conserva sus zonas para leer, sin agregar ni cambiar.
- **El formulario** (`ZoneFormPage`): un nombre y una zona, por dos caminos que llegan a lo mismo:
  - en el mapa (`GeofenceEditor`): al terminar un dibujo o un ajuste, los campos del editor sin mapa toman la zona;
  - sin mapa: la forma (círculo o polígono); del círculo, la latitud y la longitud del centro y el radio, con campo numérico y control deslizante; del polígono, la tabla de vértices (de 3 a 50) con agregar y quitar. «Ver en el mapa» revisa los campos y vuelve a abrir el editor con esa zona, enmarcada.

  En el navegador revisa lo mismo que la API rechaza (nombre de hasta 100 caracteres, grados en rango con hasta seis decimales, radio entero de 50 a 2,000 m, de 3 a 50 vértices), y los rechazos de la API quedan en su campo: un vértice (`polygon.coordinates[0][i]`) en su fila, el polígono que se cruza a sí mismo (`polygon`) en la tabla y el nombre repetido (`DuplicateGeofenceName`) en el nombre. El alta lleva `Idempotency-Key` (`POST /work-sites/{id}/geofences`). El cambio lleva `If-Match` con la etiqueta de la zona (`PUT /geofences/{id}`), es una versión nueva y la pantalla dice que los registros anteriores conservan la zona con la que se evaluaron (RF-ADM-004 CA2). Si alguien la cambió antes (412), ofrece volver a leerla; si la autenticación dejó de ser reciente (401), pide confirmarla.
- **Desactivar:** con la etiqueta de la zona (`POST /geofences/{id}/deactivate`); la zona sigue en la lista de las desactivadas.
- **Reautenticación:** guardar y desactivar piden una autenticación reciente (`ReauthPanel`, como la red de la oficina). Si no lo es, el formulario la pide antes de abrirse, para no perder un dibujo.
- **El gate TST-090:** RF-ADM-004 entra al registro (§4 lo había sacado hasta tener sus dos CA). CA1 tiene el alta del polígono de 8 vértices en la API (10b-1) y su lista y mapa en la web (esta parte). Para CA2 se agrega la prueba que faltaba en el marcaje: tras un cambio de radio, el marcaje anterior conserva el resultado, la versión y la distancia de su momento en su fila, en su detalle y en su asiento, y el posterior se evalúa con la versión nueva.
- **`@jornada/map`:** `ZonesMap` muestra varias zonas, solo para ver (relleno y contorno con el color primario, enmarcadas con `fitBounds` y actualizadas con `setData` sobre el mismo mapa), `boundsOfShapes` da la caja de los vértices, y `GeofenceEditor` enmarca la zona con la que abre.

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` las pantallas de zonas piden `Geofence.View` y también `Organization.View`, porque sin el centro no hay nombre, ubicación ni zona horaria para las fechas. La matriz de permisos da `Geofence.View` a DeviceAdmin sin `Organization.View`, así que DeviceAdmin ve "Sin acceso", aunque UX-092 dice "DeviceAdmin: lectura". Lo que DeviceAdmin necesita de las zonas lo resuelve UX-093 (kioscos) en su bloque.
- `SUPUESTO:` sin advertencia de "radio mayor al umbral antifraude" (UX-092, 08 F17). El umbral no existe ni en `RegulatoryParameterSet` ni en la política del marcaje, y escribirlo como constante rompería la regla de los parámetros versionados; F17 pide además un reporte de geocercas con radio mayor al umbral, que es de otro bloque.
- **Dos caminos, una zona:** el formulario guarda siempre los campos del editor sin mapa; el mapa solo los llena. Así lo que se guarda es lo que se lee en palabras, y quien no usa puntero hace lo mismo que quien dibuja.
- **Validación en el navegador sin geometría:** el navegador no calcula si el polígono se cruza ni si la zona sale de México. Lo responde la API (10a-1), y el error queda en la tabla de vértices.

**De la revisión de 10f-2 (Eduard0corona/ChecadorDigital#219), corregido aquí:**

- **MINOR, la versión de Terra Draw:** ADR-IMP-007 decía que el catálogo fijaba la versión menor, pero `pnpm-workspace.yaml` usaba `^1.40.0` y `^1.5.0`, que dejan pasar las menores. Ahora usa `~1.40.0` y `~1.5.0`, como `maplibre-gl`: una menor nueva entra solo con un cambio explícito del catálogo, revisado con las pruebas del editor. El lockfile no cambia de versión.
- **La tecla Supr en el editor** (no confirmado por la revisión; confirmado aquí en el código de Terra Draw 1.40.0): en el modo de selección, Supr borraba la zona del mapa y el editor no avisaba, así que el formulario se quedaba con la zona anterior y la guardaba aunque el mapa ya no la mostrara. El modo de selección ya no escucha Supr: la zona se borra con «Borrar la zona», que avisa `null`. Escape sigue soltando la selección.

**Trazabilidad:**

| ID | Prueba |
|---|---|
| RF-ADM-004 CA1, UX-092 (varias zonas por centro, la lista con su vigencia, el mapa) | `Zones.test.tsx` › `RF_ADM_004_CA1_lists_the_zones_in_words_and_shows_the_active_ones_on_the_map_of_the_work_site`; `ZonesMap.test.tsx` |
| RF-ADM-004, UX-092 (dibujar círculo o polígono en el mapa; alta idempotente) | `Zones.test.tsx` › `RF_ADM_004_a_zone_drawn_on_the_map_fills_the_fields_and_is_saved_with_an_idempotency_key`; `GeofenceEditor.test.tsx` › *shows the zone saved before ready to adjust and framed…* |
| RF-ADM-004 CA2 (cambio como versión nueva con `If-Match`; "Los registros anteriores conservan la zona…") | `Zones.test.tsx` › `RF_ADM_004_CA2_a_change_is_a_new_version_sent_with_the_etag_and_says_the_earlier_punches_keep_theirs` |
| RF-ADM-004 CA2 en el marcaje (tras un cambio de radio, el anterior conserva `Inside` con la versión de 450 m y 0 m en su fila, su detalle y su asiento; el posterior, `Outside` con la de 150 m) | `StructureEndpointsTests` › `RF_ADM_004_CA2_after_a_change_of_radius_the_earlier_punches_keep_the_result_evaluated_with_the_geofence_of_their_moment` |
| TST-090 (RF-ADM-004 con una prueba nombrada por CA) | `tools/gates/implemented-rf.txt`; `python3 tools/check_rf_tests.py` |
| UX-092, WCAG 2.5.7 y 2.1.1 (editor sin mapa: latitud, longitud y radio, tabla de vértices) | `Zones.test.tsx` › `WCAG_2_5_7_a_polygon_is_written_by_its_vertices_without_the_map_and_shown_on_it` |
| UX-092 (validaciones en su campo) | `Zones.test.tsx` › *says what is missing before saving…*, *places the refusals of the API on their fields…* |
| RF-ADM-004 (reautenticación, concurrencia, desactivar) | `Zones.test.tsx` › *offers to read the zone again…*, *asks to confirm the identity before drawing…*, *deactivates a zone with its etag…* |
| RNF-013 (región con nombre, tabla equivalente) | `Zones.test.tsx`, `ZonesMap.test.tsx`; axe en la E2E de 10h |
| UX-092 (lo que se guarda es lo que muestra el mapa: Supr no borra la zona sin avisar); MINOR de Eduard0corona/ChecadorDigital#219 (`~` en el catálogo) | `GeofenceEditor.test.tsx` › *draws over that map with a circle on the sphere of 64 vertices, a polygon, and a select mode that adjusts each one*; `pnpm-workspace.yaml` |

**Cambios a docs propuestos:**

- 09 UX-092 o la matriz de 08: decir qué lee DeviceAdmin de un centro. O UX-092 queda "TenantAdmin (DeviceAdmin: lectura de zonas desde UX-093)", o DeviceAdmin recibe `Organization.View` en su alcance.
- 08 F17 y 04: el umbral del radio como parámetro (de la política o de `RegulatoryParameterSet`), para la advertencia de UX-092 y el reporte de F17.

## 15. El historial de una zona y simular un registro (parte 10g-2)

UX-092 pide en las zonas de un centro "lista con vigencia y versiones" y "Simular registro aquí: clic en el mapa → «Dentro» / «Fuera, a 120 m del borde»". Esta parte trae las dos sobre lo que la API ya da: `GET /geofences/{id}/versions` (10b-1) y `POST /geofences/evaluate` (10b-2, §4).

- **Simular un registro** (`Simulate`, en la página de zonas, para quien tiene `Geofence.Manage`, como pide 07): «Simular registro aquí» (`aria-pressed`) abre el panel y deja elegir un punto en el mapa. Un clic escribe el punto con seis decimales y lo simula en ese momento; sin puntero, la latitud, la longitud y «Simular» hacen lo mismo (WCAG 2.5.7 y 2.1.1). La precisión empieza en 20 m y se puede cambiar. El resultado se lee en un `role="status"`:
  - `Inside`: «Dentro de la zona Edificio.»;
  - `Outside`: «Fuera, a 250 m del borde de la zona Edificio.», con la distancia redondeada a 10 m de D34, y «a menos de 10 m» cuando el redondeo da 0;
  - `Indeterminate` sin versión: el centro no tiene zona vigente; con versión: la precisión pasa del máximo y la lectura no cabe completa en la zona (RN-142);
  - y con qué umbrales: la precisión máxima y el margen del centro o de la organización, como responde la API.

  Revisa en el navegador lo que la API rechaza (grados en rango, precisión entera de 0 a 100,000 m), y los rechazos de la API quedan en su campo. El punto se muestra en el mapa; al cerrar el panel desaparecen el punto y el clic. Solo calcula: sin `Idempotency-Key` ni reautenticación.
- **El historial** (`/configuracion/centros/{id}/zonas/{geofenceId}/historial`, `Geofence.View` y `Organization.View`; el enlace «Historial» de cada zona, para todo lector): cada versión, la más reciente primero, con su número, su forma en palabras y desde y hasta cuándo contó en la zona horaria del centro (RF-MOD-009). La vigente dice «Vigente», y una zona desactivada conserva todas sus versiones cerradas. «Ver en el mapa» (`aria-pressed`) muestra esa versión. La zona se busca entre las del centro de la dirección, así que una zona de otro centro no se lee bajo este.
- **`ZonesMap`:** `onPick` (el punto del clic, ajustado al mundo que se ve cuando el mapa da la vuelta al antimeridiano; con el cursor en cruz mientras se elige) y `point` (el punto sobre las zonas). Ahora enmarca las zonas cada vez que se mueven, y no solo al abrir: antes, si las zonas llegaban después de que el mapa estuviera listo, la página de zonas no las enmarcaba. Leer otra vez las mismas zonas no mueve el mapa que la persona acomodó.

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` la simulación empieza con una precisión de 20 m, una buena lectura de un teléfono al aire libre y la del ejemplo de RN-142. Es lo que la persona prueba, no una regla: los umbrales que deciden salen de la política, y la respuesta dice cuáles usó.
- `SUPUESTO:` se simula ahora (`at` vacío). Simular en otro momento (con las versiones y los umbrales de ese día) lo permite la API y llegaría con la revisión de un registro (UX-071), donde ese momento es el del registro.
- **Sin coordenadas en ningún registro:** el punto simulado no es de una persona, pero igual solo viaja en el cuerpo del POST, nunca en la URL ni en la telemetría (PRV-015).

**MINOR de Eduard0corona/ChecadorDigital#220 (10g-1), cubierto aquí:** el mapa de 10g-1 solo encuadraba las zonas que ya estaban cuando el mapa cargaba. Si la lista llegaba después (estilo en caché, API lenta), las zonas se pintaban pero el mapa se quedaba en el centro o en todo México. El `ZonesMap` de esta parte ya encuadra cada vez que cambia la caja de las zonas, también la primera vez que llegan, y ahora una prueba lo sostiene (`load()` sin zonas y luego llegan; falla con el `ZonesMap` de 10g-1).

**Trazabilidad:**

| ID | Prueba |
|---|---|
| RF-ADM-004, UX-092 "Simular registro aquí" (clic en el mapa → dentro o fuera por cuánto) | `Zones.test.tsx` › `RF_ADM_004_a_click_on_the_map_simulates_a_punch_there_and_says_inside_or_outside_by_how_much`; `ZonesMap.test.tsx` › *picks the point clicked only when asked…* |
| UX-092, WCAG 2.5.7 y 2.1.1 (simular sin mapa; validación y rechazos en su campo; los tres resultados de RN-142) | `Zones.test.tsx` › `WCAG_2_5_7_a_point_is_simulated_from_its_written_coordinates_without_the_map` |
| RF-ADM-004 CA2, UX-092 (lista con vigencia y versiones, en la zona del centro) | `Zones.test.tsx` › `RF_ADM_004_CA2_the_history_lists_each_version_with_its_moments_in_the_zone_of_the_work_site_and_shows_the_chosen_one`, *keeps the history of a deactivated zone…* |
| Aislamiento entre centros en la web (una zona de otro centro no se lee bajo este) | `Zones.test.tsx` › *says a zone that is not of this work site has no history here…* |
| Enmarcar las zonas que llegan después (también las que llegan cuando el mapa ya cargó; MINOR de Eduard0corona/ChecadorDigital#220) | `ZonesMap.test.tsx` › *frames the zones that arrive after the map is ready…*, *shows the zones again when they change… frames them only when they move* |
| RNF-013 (`aria-pressed`, `role="status"`, la tabla de versiones como equivalente del mapa) | `Zones.test.tsx`; axe en la E2E de 10h |

**Cambios a docs propuestos:**

- Ninguno nuevo.

## 16. El punto del centro y el aviso de una regla sin zona (parte 10g-3)

UX-092 pide en el centro la "ubicación con pin manual o coordenadas pegadas", y RF-ADM-003 CA2 que "se advierte al guardar la regla" que exige la zona en un centro sin geocerca (09 UX-096). La API ya guarda el punto y busca su municipio (10c-2, §7), y ya responde el aviso (10b-3, §5). Esta parte los lleva a la web.

- **El punto en el formulario del centro** (sección «Ubicación» de `WorkSiteFormPage`): la latitud y la longitud se escriben o se pegan, o se eligen con un clic en un mapa que se abre con «Elegir en el mapa» (`aria-expanded`). Un clic escribe el punto con seis decimales y el mapa lo muestra. «Quitar la ubicación» lo borra. El navegador revisa lo mismo que la API antes de enviar: las dos coordenadas o ninguna, dentro de México (latitud de 14 a 33 y longitud de -119 a -86), con hasta seis decimales. Cada error queda en su campo.
- **El municipio va con el punto.** Si el punto no cambia, el `PUT` conserva el municipio que tiene la API, porque lleva el borrador entero. Si el punto se mueve o se quita, el formulario no manda municipio, así que la API busca el del punto nuevo (§7) o deja el centro sin municipio. Mientras tanto, la zona sugerida dice «La sugerida por el municipio del punto (se busca al guardar)», porque el navegador no conoce el municipio que encontrará la API. La zona guardada no cambia sola: el `PUT` manda la que tiene el formulario.
- **Las coordenadas viajan como texto**, tal como se escribieron (07 §1.4: un decimal puede viajar como su texto). Así los seis decimales llegan sin el redondeo de un `number` de JavaScript.
- **MapLibre fuera del formulario:** el mapa (`SiteLocationMap`, sobre `ZonesMap` sin zonas) es un *chunk* aparte que solo se carga al abrirlo. Quien escribe las coordenadas, o la E2E que crea un centro, no lo descarga.
- **El aviso al guardar una regla** (`VerificationRulesPage`): el formulario pasa a la lista los `warnings` de la respuesta junto con el nombre de la regla. La lista sigue diciendo «Guardaste la regla…» y, debajo, en un `role="status"` con encabezado, nombra cada centro sin zona activa y explica qué pasa ahí: la ubicación no tiene con qué compararse y el registro queda en revisión, salvo que pase otro método de su fila (RN-142, D18). Quien tiene `Geofence.View` ve además «Ver sus zonas», que lleva a la página de zonas del centro. Un aviso de otro tipo muestra el `message` de la API. El estado del historial se revisa antes de usarlo: solo se muestran avisos que tienen la forma de la API.

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` quitar el punto también quita el municipio. El único camino de la web a un municipio es el punto (el código no está en pantalla), y un municipio que vino de un punto equivocado no debe quedarse. La zona guardada sí se queda.
- `SUPUESTO:` el aviso de `PUT /policies/Verification/rule_id` no se muestra todavía porque la web no tiene editor de valores de política (UX-096 lo pone en la pestaña Verificación del grupo). Ese editor lo mostrará con este mismo componente. El aviso al guardar el texto de la regla ya está.
- **Sin coordenadas en ningún registro:** el punto de un centro es configuración, no un dato personal. Aun así, solo viaja en el cuerpo del `POST`/`PUT`, nunca en la URL ni en la telemetría (PRV-015).

**MINOR de Eduard0corona/ChecadorDigital#222 (10g-2), corregido aquí:** un clic en el mapa con la precisión mal escrita cambiaba la latitud y la longitud al punto nuevo, pero el estado seguía diciendo el resultado del punto anterior y el punto del mapa no se movía. Ahora el clic mueve el punto al momento y una validación que falla borra el resultado anterior (`simulate.reset()`), al enviar con el botón o con un clic. No se pide nada a la API hasta que el formulario es válido.

**Trazabilidad:**

| ID | Prueba |
|---|---|
| UX-092 "ubicación con pin manual o coordenadas pegadas" (escribir, elegir en el mapa abierto a pedido, quitar) | `WorkSites.test.tsx` › *sends the coordinates written for a new work site as written…*, *picks the point with a click on a map opened on demand…*, *removes the point of a work site…* |
| RF-ADM-003, §7 (el municipio va con el punto; la zona guardada se queda) | `WorkSites.test.tsx` › *a point moved sends no municipality…*, *changes a work site with its ETag and keeps … its coordinates, its municipality…* |
| RF-ADM-003 (validación del punto como la API) | `WorkSites.test.tsx` › *asks for both coordinates or neither, inside Mexico and with at most six decimals…* |
| RF-ADM-003 CA2 (el aviso al guardar la regla, con el camino a las zonas de cada centro) | `VerificationRules.test.tsx` › `RF_ADM_003_CA2_saving_a_rule_that_asks_for_the_zone_warns_of_each_work_site_without_one_and_leads_to_its_zones`, *names the work site without a zone, without a way to its zones…*, *shows no warning when…* |
| RNF-013 (`aria-expanded`, región con nombre, `role="status"` con encabezado) | `WorkSites.test.tsx`, `VerificationRules.test.tsx`; axe en la E2E de 10h |
| UX-092 (un clic que no se puede simular no deja a la vista el resultado de otro punto); MINOR de Eduard0corona/ChecadorDigital#222 | `Zones.test.tsx` › `RF_ADM_004_a_click_that_cannot_be_simulated_leaves_no_earlier_result_behind` |

**Cambios a docs propuestos:**

- 09 UX-096: el aviso de RF-ADM-003 CA2 también al guardar el texto de la regla, con el camino a las zonas de cada centro.

## 17. La ubicación al registrar en `/mi` (parte 10h-1)

RF-VER-001 pide que el cliente tome la ubicación "solo al marcar", con una lectura de hasta 15 s y una precisión objetivo de 50 m, y que no la pida si la regla no la exige. 09 UX-004 pide explicar antes de que aparezca el permiso del sistema, y solo los permisos que exige la regla. La API ya recibe `evidence.location` (10d-1, §9) y `/me/punch-context` ya dice qué métodos pide cada tipo y el umbral de precisión de la persona (10e, §11). Esta parte lleva la lectura al panel de registro de la web.

- **Solo cuando la regla la pide** (`locationAskedBy`): si alguna alternativa del tipo nombra `Geofence`, la lectura es para la zona del centro. Si solo nombra `FreeLocation`, es una lectura libre. Si no nombra ninguna, el navegador no pide nada y el sobre queda igual que antes, sin `evidence`. El tipo de cada botón decide por separado: la entrada puede pedirla y la salida no.
- **La explicación va antes del permiso:** debajo de los botones, cuando algún registro que se ofrece lee la ubicación, el panel dice que el navegador pedirá la ubicación, para qué se usa (confirmar que está en la zona de su centro, o dejar constancia de dónde registró) y que no se sigue a la persona durante el día. El texto aparece antes del primer toque, así que el diálogo del navegador nunca llega sin aviso.
- **Una lectura, solo al tocar** (`readLocation`): el toque abre un `watchPosition` con alta precisión, sin posiciones guardadas (`maximumAge: 0`) y con el límite de 15 s. Termina en cuanto una posición es tan precisa como el umbral de la persona (`max_accuracy_m`, o 50 m si el día no lo da). Al vencer el plazo usa la más precisa que obtuvo (CA2). Un rechazo del permiso la termina de inmediato. El *watch* siempre se cierra, también si el navegador respondió antes de que `watchPosition` regresara. Mientras busca, el botón queda ocupado y el estado dice «Buscando tu ubicación…».
- **La lectura como la toma la API** (`evidenceOf`): seis decimales (unos 11 cm, lo mismo que guarda la API de un centro), un valor que redondea a cero sin signo (un punto, un texto, un compromiso), la precisión redondeada hacia arriba al metro (nunca mejor que lo que dijo el navegador) y `fixAt` en UTC con milisegundos. El navegador no dice si una posición es simulada o aproximada, así que `mocked` y `approximate` van en `false`; las heurísticas del servidor las buscan (BLK-F1-018).
- **Sin lectura, el registro se envía igual** (D18): si la persona niega el permiso, si no llega una posición a tiempo, si la página no tiene geolocalización (fuera de un contexto seguro) o si el navegador falla, el sobre va sin `evidence`. El servidor evalúa el método sin lectura y el registro queda «en revisión»; nunca se pierde. Debajo del resultado, un `role="alert"` explica qué pasó, cómo darla la próxima vez (permitirla en el navegador o encender la ubicación del equipo) y por qué la pide la empresa (CA3). Tras un rechazo del servidor no aparece, porque su propio texto dice por qué no se registró.
- **La alternativa de CA3 es otro canal que la regla del día permite** («También puedes registrar desde la app», «en el kiosco» o «con tu supervisor», con los canales de `/me/punch-context`): el mismo texto que arma «dónde registrar» (RF-VER-010). Si la regla no permite más canal que la web, el aviso no ofrece ninguno, porque un registro desde un canal que la regla no permite se rechaza (RN-141 `ChannelNotAllowed`). Los otros métodos de la fila (QR, foto) no se hacen desde el navegador; el QR es del kiosco, que ya aparece como canal.
- **El registro perdido se reenvía con su misma lectura:** el reintento manda el mismo cuerpo, con la misma ubicación, y no vuelve a pedirla al navegador (RN-023).
- **Sin coordenadas fuera del cuerpo del `POST`** (PRV-015): la lectura no va en la URL, en la telemetría ni en el almacenamiento del navegador, y el panel no la muestra.

**Decisiones y supuestos de la parte:**

- `SUPUESTO:` la lectura termina en cuanto alcanza el umbral de la persona (`max_accuracy_m`, el que decide en RN-142), aunque sea más amplio que 50 m. Esperar una lectura más fina retrasaría cada registro del navegador (cuya posición suele venir de las redes cercanas, a decenas de metros) sin cambiar lo que el método puede decidir.
- `SUPUESTO:` una posición que la API no aceptaría (precisión de más de 100,000 m, fuera del globo o con una hora que 07 `fixAt` no toma) se descarta como si no hubiera llegado. Enviada, rechazaría el sobre completo (RN-143 `MalformedEnvelope`) y el registro se perdería; sin ella, el registro va «en revisión».
- `SUPUESTO:` la hora del sobre (`deviceWallClock`) es la del toque, no la del final de la lectura. La hora que cuenta de un registro en línea es la de recepción en el servidor; la del sobre es la que dijo el equipo al tocar.
- **Sin `Permissions-Policy`:** el permiso del navegador ya queda limitado a nuestro origen, porque la página no se puede incrustar (`frame-ancestors 'none'`). Una política de permisos para toda la web es una decisión aparte, no de esta parte.

**MINOR de Eduard0corona/ChecadorDigital#223 (10g-3), corregido aquí:** el mapa del formulario del centro es un `lazy()` con solo un `Suspense`. Si su *chunk* no se descargaba (un *hash* viejo después de un despliegue, o sin red), el error subía a la ruta, cuya página de error sustituía el formulario y se perdía lo capturado. Ahora un *boundary* local (`PartBoundary`) lo detiene y pone en su lugar «No se pudo abrir el mapa», que pide escribir la latitud y la longitud; el formulario se queda con lo que tenía. Lo mismo pasa si MapLibre falla al abrir el mapa (sin WebGL). El mapa es opcional: las coordenadas siempre se pueden escribir (WCAG 2.5.7).

**Trazabilidad:**

| ID | Prueba |
|---|---|
| RF-VER-001 "solo al marcar"; UX-004 en la web (explicación previa, solo si la regla la pide) | `PunchPanel.test.tsx` › *says before the browser asks that the rule reads the zone, and sends one reading taken at the moment of the punch (RF-VER-001)*, *says that a free reading leaves a record of where…*, *asks nothing of a rule that does not read the location…*; `location.test.ts` › *locationAskedBy…* |
| RF-VER-001 (timeout de 15 s, precisión objetivo de 50 m o el umbral de la persona) | `location.test.ts` › *asks for a fresh, precise reading with the timeout of 15 s…*, *targetAccuracyOf…* |
| RF-VER-001 CA2 (se reintenta hasta el timeout y se registra la mejor) | `location.test.ts` › `RF_VER_001_CA2_keeps_reading_until_the_timeout_and_then_records_the_most_accurate_reading_it_got`, *gives nothing when the time runs out without a position…* |
| RF-VER-001 CA3, D18 (permiso negado o sin lectura: se envía igual, en revisión, con la explicación y la alternativa) | `PunchPanel.test.tsx` › `RF_VER_001_CA3_without_the_location_the_punch_still_goes_en_revision_and_says_why_it_is_needed_and_how_to_give_it` (negado y sin lectura), *a failure of the browser itself is a reading not given…*; `location.test.ts` › *ends at once when the person refuses the location (RF-VER-001 CA3)*, *gives nothing, without waiting, where the browser has no geolocation…* |
| 07 `LocationEvidence` (patrones, precisión hasta 100,000 m, `fixAt`) | `location.test.ts` › *evidenceOf…*, *isUsable…* |
| RF-VER-001 CA3 "el método alternativo configurado" (solo los canales que la regla del día permite, nunca uno que rechazaría; RN-141) | `PunchPanel.test.tsx` › *offers as the alternative of CA3 only the other channels the rule of the day allows, never the app it would refuse (RN-141)…* (con kiosco, con kiosco y supervisor, solo la web), `RF_VER_001_CA3_…` (con la app) |
| RN-023 (el perdido se reenvía con su misma lectura) | `PunchPanel.test.tsx` › *a lost punch goes again with the same body and its same reading…* |
| RF-MAR-005 (el botón ocupado mientras busca) | `PunchPanel.test.tsx` › *says it is looking for the location and keeps the button busy meanwhile…* |
| RNF-013 (`role="status"` mientras busca, `role="alert"` del aviso) | `PunchPanel.test.tsx`; axe en la E2E de 10h-2 |
| UX-092 (un mapa que no abre no se lleva el formulario del centro); MINOR de Eduard0corona/ChecadorDigital#223 | `WorkSites.test.tsx` › *a map that cannot open leaves a notice in its place and the form with what was written…*; `PartBoundary.test.tsx` › *puts the fallback in place of a lazy part whose chunk does not download…* |

**Cambios a docs propuestos:**

- 09 UX-004: la variante web de la explicación previa (texto bajo los botones del panel, sin hoja modal) y el aviso de CA3 después del resultado.

## 18. La E2E, la referencia del municipio y el cierre (parte 10h-2)

10 BLK-F1-010, "Terminado cuando": RF-VER-002 CA1–CA3 y RF-VER-003 CA1/CA2; TST-032 (la parte `Outside` → `UnderReview`); TST-061 (la bandera `mocked`); una prueba que demuestra cero llamadas HTTP salientes durante la geocodificación; y que el compromiso de ubicación se verifica con la sal. 11 TST-097 pide además que el mapa no hable con terceros. Esta parte completa lo que faltaba y registra los requisitos en el gate. No agrega tablas, migraciones ni endpoints.

| Qué | Dónde | Cómo |
|---|---|---|
| La referencia del municipio en las respuestas | `IMunicipalityLocator.FindAsync`, `SqlMunicipalityLocator`, `PunchViews`, `RecordPunch`, `GetPunch`, `ListMyPunches`, `SearchPunches` | RF-VER-003 CA1 dice que el marcaje en Culiacán es `Valid` "con «Culiacán, Sin.»", y 07 lo muestra en `municipality` del 201. Hasta 10h-1 el marcaje guardaba la clave del municipio (10d-1, §9), pero sus respuestas mandaban `municipality: null`. Ahora el 201, el reenvío del original, el detalle, el comprobante, el historial propio y la búsqueda de RH leen la referencia («Culiacán, Sin.») de la base local por su clave, con una consulta por página. Un marcaje sin lectura, o fuera de todo municipio, sigue en `null`. El comprobante de la web ya la mostraba cuando llegara (`PunchReceipt`, BLK-F1-007). |
| Las zonas de un centro en la E2E, con TST-097 | `web-admin.spec.ts` (paso 8), `MapView` | El administrador abre las zonas de un centro: el mapa vacío con su atribución, el acercamiento, una zona nueva de 150 m vista en el mapa y guardada, y «Simular registro aquí» dentro de ella. axe en la página y en el formulario, con sus capturas. Desde ese paso, cualquier solicitud a un host que no sea el de la API falla la prueba, y al final el mapa pidió sus recursos a `/api/v1/map/`. La atribución de OpenStreetMap (ODbL) va como `customAttribution`, así que se ve aunque el mapa base no cargue (en la E2E no hay mapa base). La CSP del mapa la prueba 10f-2 (§13). |
| El trabajador con y sin ubicación en la E2E | `web-sign-in.spec.ts`, `Jornada.E2E.Seed` | La siembra le da al trabajador una regla web con ubicación libre (por política de nivel `Employee`). Con la geolocalización del navegador permitida, el panel explica antes del toque y la entrada queda `Pass`. Con el permiso retirado, la salida se envía igual, queda «en revisión» y el aviso de RF-VER-001 CA3 explica por qué. axe en cada paso. |
| El gate TST-090 | `tools/gates/implemented-rf.txt`, `StructureEndpointsTests.Location` | RF-VER-002 y RF-VER-003 se registran con `BLK-F1-010`. La prueba de Culiacán se llama `RF_VER_003_CA1_…` y comprueba la referencia y la zona en cada lectura. |

### Decisiones y `SUPUESTO:` (parte 10h-2)

- **RF-VER-001 no se registra en este bloque.** 10 le da a BLK-F1-010 "RF-VER-001 (servidor)" y a BLK-F1-012 "RF-VER-001 CA1–CA3" en su "Terminado cuando". El CA1 son los permisos del paquete de la app (TST-077 en el *build* de release), y la app todavía no lee la ubicación. Las pruebas de la web de CA2 y CA3 (10h-1, §17) ya llevan su nombre y contarán cuando BLK-F1-012 lo registre con la prueba del paquete.
- `SUPUESTO:` **un código que la base ya no tiene da `municipality: null`**, sin error. La carga mensual reemplaza la base (10c-3, §8). Si el INEGI retira o renumera un municipio, el marcaje conserva su clave, que es la evidencia, y solo su referencia legible queda sin texto.
- **La referencia se lee al responder; no se guarda en el marcaje.** 06 ENT-Punch guarda `MunicipalityCode`, no el texto. El nombre de un municipio no cambia lo que se evaluó, y la cadena guarda el compromiso y la zona de captura, no el nombre.
- **La E2E del trabajador usa la ubicación libre, no una geocerca.** La siembra no dibuja zonas, y la libre basta para el camino del navegador: pedir, leer, enviar y, sin permiso, enviar sin lectura. La geocerca en el marcaje la prueba la integración (`StructureEndpointsTests.Geofence`, 10d-2).
- **La CSP de TST-097 no se vuelve a probar en la E2E.** La prueba de 10f-2 revisa que la CSP del mapa solo permite el origen propio. La E2E prueba lo que la CSP no puede ver: que la página nunca intenta otro host.

**MINOR de Eduard0corona/ChecadorDigital#224 (10h-1), corregido aquí:** `isUsable` dejaba pasar una lectura con hora del año 9999, pero `LocationReading.Fix` acepta los años 2 a 9998 (§2), así que la API habría rechazado el sobre entero (RN-143 `MalformedEnvelope`) y el registro no habría quedado. Ahora el límite es el primer instante de 9999. `location.test.ts` › *takes a reading … with a time up to the last of 9998…* y *refuses … with a time 07 does not take* prueban los dos lados.

### Trazabilidad del cierre

| Requisito del "Terminado cuando" | Prueba |
|---|---|
| RF-VER-002 CA1 (dentro, `Valid`) | `GeofenceRuleTests.RF_VER_002_CA1_inside_the_building` (10a-1); `StructureEndpointsTests.Geofence` › *inside its geofence a punch is valid…* (10d-2, integración) |
| RF-VER-002 CA2 (fuera a 250 m del borde, `UnderReview`) y TST-032 (la parte `Outside` → `UnderReview`) | `GeofenceRuleTests.RF_VER_002_CA2_outside_by_250_m` (10a-1); `StructureEndpointsTests.Geofence` › *…outside or without a reading it goes to review with the distance of D34* (10d-2) |
| RF-VER-002 CA3 (la versión vigente a la hora confiable) | `GeofenceRuleTests.RF_VER_002_CA3_the_version_in_force_at_the_trusted_time` (10a-1); `StructureEndpointsGeofenceContextTests.RF_VER_002_CA3_the_punch_context_gives_the_geofences_in_force…` (10e) |
| RF-VER-003 CA1 (Culiacán: `Valid`, «Culiacán, Sin.», `America/Mazatlan`) | `StructureEndpointsLocationTests.RF_VER_003_CA1_a_free_location_in_Culiacan_is_valid_as_Culiacan_Sin_in_America_Mazatlan…` (esta parte, integración); `MunicipalityLocatorTests` › *a point is in the municipality whose boundary holds it…* y *the municipalities of the codes of recorded punches are found by code…* |
| RF-VER-003 CA2 y TST-061 (simulada → `MockLocationDetected`, `UnderReview`) | `LocationReadingTests.RF_VER_003_CA2_a_simulated_free_location_passes_and_goes_to_review` (10a-2); `StructureEndpointsLocationTests.RF_VER_003_CA1_…` (Bruno, con `mocked`, en revisión con las tres señales) |
| Cero llamadas HTTP salientes al geocodificar | `MunicipalityLocatorTests.Locating_a_point_sends_no_HTTP_request_out_of_the_process` (10c-2) |
| El compromiso se verifica con la sal | `StructureEndpointsLocationTests.RF_VER_003_CA1_…`: HMAC-SHA256 con la sal de `time.PunchLocation` sobre el mensaje de 05 §5.3 da el `LocationCommitment` del marcaje y el `locationCommitment` de su entrada, y `jornada-verify` pasa (10d-1) |
| TST-097 (mapas sin terceros, atribución visible) | `web-admin.spec.ts` paso 8 (esta parte); `MapView.test.tsx` (la atribución propia); la CSP del mapa en 10f-2 |
| RF-VER-001 en la web (no se registra; ver arriba) | `location.test.ts`, `PunchPanel.test.tsx` (10h-1); `web-sign-in.spec.ts` con y sin permiso (esta parte) |

Registra en el gate RF-VER-002 y RF-VER-003 (TST-090). RF-ADM-003 y RF-ADM-004 ya estaban registrados (10b-3 y 10g-1).

**Cambios a docs propuestos:**

- 07 `PunchSummary.municipality`: decir que es la referencia legible ("Culiacán, Sin.") de la base local, y `null` sin lectura o fuera de todo municipio.
- 10 BLK-F1-012, "Terminado cuando": nombrar que las pruebas de la web de RF-VER-001 CA2 y CA3 (BLK-F1-010) cuentan junto con las de la app.
