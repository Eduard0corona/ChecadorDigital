# BLK-F1-010 — Geocercas, ubicación y referencia local

> **Estado (5-dic-2026):** en curso. La parte 10a-1 está en `main` (Eduard0corona/ChecadorDigital#206), y la parte 10a-2 es este PR.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-009. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-009.
>
> El bloque (10 BLK-F1-010) evalúa en el servidor dónde marca un trabajador: geocercas versionadas por centro (círculo de 50 a 2,000 m o polígono de hasta 50 vértices) con la regla de RN-142, ubicación libre, la referencia legible del municipio sin salir de México y el mapa del editor (ADR-022). Se entrega en partes, cada una en su PR:
>
> 1. **10a**: el núcleo puro, sin tablas ni rutas, en dos PR:
>    - **10a-1** (§1): la geometría de Organización. Distancia sobre el elipsoide, UTM, formas válidas, RN-142, los dos redondeos de D34 y varias geocercas por centro (ADR-IMP-006);
>    - **10a-2** (este PR; §2): la lectura de ubicación en TimeTracking. Su forma (07 `LocationEvidence`), el compromiso `locationCommitment` (05 §5.3), los detectores `MockLocationDetected`, `LowLocationAccuracy` y `ApproximateLocationOnly`, y la ubicación libre.
> 2. **10b**: las geocercas en la API, en dos PR:
>    - **10b-1**: `org.Geofence` y `org.GeofenceVersion` (con `geography` y GeoJSON), su alta, su nueva versión, su desactivación y su historial, con reautenticación y auditoría con antes y después (RF-ADM-004);
>    - **10b-2**: "simular marcaje en este punto" (`POST /geofences/evaluate`), la consulta de Organización para el marcaje, `max_accuracy_m` y `margin_m` en la política del marcaje, y el aviso de RF-ADM-003 CA2.
> 3. **10c**: la referencia local en Plataforma. `plat.Municipality` con el Marco Geoestadístico del INEGI cargado desde nuestro Blob, municipio → zona IANA, y una prueba de que geocodificar no hace ninguna llamada de red.
> 4. **10d**: la ubicación en el marcaje, en dos PR:
>    - **10d-1**: el sobre acepta `evidence.location`; `time.PunchLocation` cifrada, con sal y `RetainUntilUtc` a 90 días; `locationCommitment` en la cadena; ubicación libre; zona de captura por municipio (RN-001);
>    - **10d-2**: el evaluador de geocercas en el marcaje: `GeofenceResult`, la distancia a 100 m en `Punch` y en la cadena, y la distancia a 10 m en `PunchLocation` (D34).
> 5. **10e**: `/me/punch-context` con la ubicación que pide la regla y las geocercas vigentes en GeoJSON.
> 6. **10f**: el mapa (ADR-022), en dos PR: los mosaicos PMTiles servidos por rangos desde Mexico Central, y `@jornada/map` con su editor.
> 7. **10g**: UX-092, las zonas de un centro en la web, con un editor alternativo sin mapa.
> 8. **10h**: la ubicación en el portal `/mi`, la E2E con geolocalización y axe, TST-097, y el cierre del bloque.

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
  - `fixAt` como un `Instant` de 07, en UTC con milisegundos;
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
