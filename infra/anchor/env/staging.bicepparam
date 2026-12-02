// staging: política de 1 día, desbloqueada (BLK-F0-008).
using '../main.bicep'

param environmentName = 'staging'
param retentionDays = 1

// Lo pasa infra/scripts/deploy.py solo después de comprobar en Azure que la política ya está bloqueada (un PUT sobre una
// política bloqueada falla); sin la variable, false.
param immutabilityPolicyLocked = bool(readEnvironmentVariable('JORNADA_WORM_POLICY_LOCKED', 'false'))
