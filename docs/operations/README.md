# Operaciones

Runbooks y entornos (dev, staging, prod en Azure Mexico Central): despliegue, respaldo y restauración, simulacros de recuperación probatoria (TST-100), respuesta a incidentes y rotación de secretos. Referencia: `docs/normative/v0.4/specs/05-arquitectura.md` §18–§19.

- [Arranque de Azure](azure-bootstrap.md): lo que crea el dueño antes del primer despliegue (grupo de administración, identidades OIDC, grupo administrador de SQL, entornos y variables de GitHub) y el primer despliegue con `cd-infra.yml` (BLK-F0-008).
- [Marco Geoestadístico](marco-geoestadistico.md): convertir y publicar los municipios del INEGI que el Worker carga cada mes en `plat.Municipality`, y cómo leer su alerta (BLK-F1-010).
- [Mapa base](mapa-base.md): recortar México de una compilación de Protomaps y publicar el archivo PMTiles, las fuentes y los íconos que la API sirve al mapa, cada trimestre (BLK-F1-010).
