// prod: 10 años, extensible; el pipeline la bloquea después del despliegue (ADR-003, 05 §5.6).
using '../main.bicep'

param environmentName = 'prod'
param retentionDays = 3650
