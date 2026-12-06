# ADR-IMP-006 · La geometría de las geocercas: el elipsoide, un UTM propio, el redondeo y varias geocercas por centro

## Contexto

- 05 §7.2 evalúa las geocercas en el servidor con NetTopologySuite. Un círculo se mide "por distancia geodésica (haversine)". Un polígono se evalúa "por punto-en-polígono en proyección local (UTM de la zona)".
- RN-142 da la regla: `Pass` si `accuracy ≤ max_accuracy_m` y `dist − r ≤ accuracy + margin_m`, o si `dist + accuracy ≤ r`. Si no, `Outside(dist − r)`, o `Indeterminate` cuando `accuracy > max_accuracy_m` y no cabe el círculo completo.
- D34 guarda la distancia dos veces: redondeada a 10 m para quien revisa (`time.PunchLocation`, suprimible a los 90 días) y a 100 m en el marcaje y en la cadena, para siempre. Ningún documento dice cómo se redondea una mitad.
- RF-VER-002 admite círculos de 50 a 2,000 m y polígonos de hasta 50 vértices. RF-ADM-004 admite "varias por centro (p. ej., edificio + estacionamiento)", pero no dice cómo se combinan.
- NetTopologySuite solo calcula en el plano: no mide en metros sobre la Tierra ni proyecta. La biblioteca que proyecta en .NET, ProjNet, es LGPL-2.1, una licencia que no aparece en la lista de 05 §3.4.1 (D52).
- La esfera de la *haversine* se equivoca hasta 0.5 % frente al elipsoide WGS84, el de GPS: unos 9 m a 2 km. Es casi un paso del redondeo a 10 m que ve quien revisa.

## Decisión

1. **Las distancias se miden sobre el elipsoide WGS84** con la fórmula inversa de Vincenty (1975), que se equivoca menos de un milímetro. Se aplica a un círculo (`dist − r`) y al punto más cercano del borde de un polígono.
   - Para dos puntos casi antípodas, donde la iteración no converge, se usa el círculo máximo sobre la esfera media. Solo pasa con una lectura a más de 19,000 km, que queda `Outside` de todos modos.
   - El texto "(haversine)" de 05 §7.2 se propone cambiar por "(elipsoide WGS84)" en un PR de documentación. "Distancia geodésica" ya lo dice.
2. **La proyección UTM es propia:** la serie de Krüger hasta `n⁶`, como la da Karney (2011), con factor de escala 0.9996, falso este de 500,000 m y sin falso norte.
   - Se equivoca menos de un milímetro dentro de la zona y en las vecinas. Las pruebas la comparan con PROJ 9, y la distancia de Vincenty con GeographicLib.
   - La zona de un polígono es la de la longitud media de sus vértices.
   - El plano solo decide si el polígono cubre la lectura (con su borde) y cuál es el punto más cercano del borde. Los metros salen siempre del elipsoide.
   - NetTopologySuite 2.6.0 (BSD-3-Clause) valida el polígono y calcula la cobertura y el punto más cercano. Es la versión que pide el proveedor espacial de EF Core 10, que usará la parte 10b-1.
3. **Una mitad se redondea alejándose de cero**, como redondea una persona: 250 m son 300 m al paso de 100 m. No se usa el redondeo al par, que es el que .NET usa por omisión.
   - Los dos redondeos salen de la distancia medida, nunca uno del otro: 249.9 m son 250 m al paso de 10 m y 200 m al de 100 m.
   - En el marcaje, un resultado `Inside` guarda 0 m (D34).
4. **Varias geocercas de un centro se combinan así:**
   - **Dentro de cualquiera, dentro del centro.** Se nombra la versión en la que la lectura está más adentro (la distancia más negativa).
   - **Fuera de todas:** el resultado y la distancia son los que RN-142 da a la más cercana. Todas dan el mismo veredicto: `Indeterminate` si la lectura es demasiado gruesa, `Outside` si no.
   - **Un empate** se resuelve con el `VersionId` menor, para que el mismo marcaje nombre siempre la misma versión.
   - **Sin ninguna versión vigente** a la hora confiable, el resultado es `Indeterminate` sin versión: no hay con qué comparar.
5. **Lo que el servidor acepta como forma:**
   - el centro y los vértices quedan dentro de México (los límites de `CK_WorkSite_Coords`), con a lo más seis decimales (`dec(9,6)` de 06);
   - un círculo tiene de 50 a 2,000 m de radio (RF-VER-002). La CK de 06 (≥ 30) se propone subir a ≥ 50;
   - un polígono es simple y tiene área, con 3 a 50 vértices distintos. Puede repetir el primero al final, como GeoJSON. Se guarda en sentido antihorario, el que piden RFC 7946 y el `geography` de SQL Server;
   - cada vértice queda a menos de 10 km del centro de los vértices. Una geocerca es un lugar de trabajo, y los lados rectos del plano se apartan de las geodésicas en distancias mayores.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| *Haversine*, como dice 05 §7.2 | Hasta 0.5 % de error: unos 9 m en un radio de 2 km, casi un paso del redondeo a 10 m, y suficiente para cambiar `Inside` por `Outside` en el borde |
| ProjNet para el UTM | LGPL-2.1, no listada en 05 §3.4.1. La serie de Karney son unas 60 líneas y se prueba contra PROJ |
| Un paquete con una versión .NET de GeographicLib | No hay uno oficial, y sería otra dependencia directa para una fórmula que se prueba contra la referencia |
| Medir con `geography.STDistance` en SQL Server | Hace falta SQL para cada evaluación y para la simulación. El dominio deja de ser una función pura que se prueba sin base. El `geography` queda para las consultas administrativas (06 `Area`) |
| Medir en grados con NetTopologySuite | Los grados no son metros, y su relación cambia con la latitud |
| Redondear al par | 250 m darían 200 m y 350 m darían 400 m: sorprende a quien revisa y a quien lee la constancia |
| Evaluar solo la primera geocerca del centro | RF-ADM-004 pide varias por centro. Quien marca en el estacionamiento quedaría `Outside` del edificio |
| Polígonos de cualquier tamaño | El plano de la zona deja de ser fiel, y una geocerca de decenas de kilómetros no es un lugar de trabajo |

## Consecuencias

- **Positivas:**
  - menos de un milímetro de error en la distancia que decide el veredicto y el redondeo;
  - ninguna licencia fuera de la lista;
  - la evaluación es una función pura, probada contra GeographicLib y PROJ, que sirve igual al marcaje, a la simulación del editor y a la reevaluación.
- **Negativas:**
  - el código de geodesia es propio y hay que mantenerlo. Lo sostienen los vectores de referencia de las pruebas;
  - la app, que evalúa sin conexión solo para la UX (05 §7.2), tendrá que replicar la misma matemática en TypeScript o aceptar diferencias de centímetros en el borde. El resultado del servidor manda;
  - un polígono casi degenerado (tres puntos casi alineados) es válido si tiene algo de área. RN-142 mide hasta su borde, así que se comporta como una línea con la tolerancia de la precisión.

## Estado

Propuesto (BLK-F1-010, parte 10a-1). El cambio del texto de 05 §7.2 y de la CK de 06 va en un PR de documentación.

## Trazabilidad

`BLK-F1-010`; RN-142; RF-VER-002 (CA1, CA2, CA3); RF-ADM-004 (CA1, CA2); D34, D52; 05 §7.2, §3.4.1; 06 ENT-GeofenceVersion; 03 CP-32.
