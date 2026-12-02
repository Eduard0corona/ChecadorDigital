// prod: 10 años, extensible; el pipeline la bloquea después del despliegue (ADR-003, 05 §5.6). La política cuenta días
// desde que se crea el blob: 10 años de calendario son hasta 3653 días (10 × 365 más 3 días bisiestos como máximo).
using '../main.bicep'

param environmentName = 'prod'
param retentionDays = 3653

// Lo pasa infra/scripts/deploy.py solo después de comprobar en Azure que la política ya está bloqueada (un PUT sobre una
// política bloqueada falla); sin la variable, false.
param immutabilityPolicyLocked = bool(readEnvironmentVariable('JORNADA_WORM_POLICY_LOCKED', 'false'))
