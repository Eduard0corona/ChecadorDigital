// dev: integración continua de main (05 §18.1). Sin locks: se puede recrear.
using '../main.bicep'

param environmentName = 'dev'
param logDailyQuotaGb = '0.5'
param registrySku = 'Basic'
param protectFromDeletion = false
