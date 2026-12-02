// staging: topología de prod a menor escala, solo datos sintéticos (05 §18.1, SEC-053). Se puede apagar fuera de
// ventanas de pruebas.
using '../main.bicep'

param environmentName = 'staging'
param logDailyQuotaGb = '1'
param registrySku = 'Standard'
param protectFromDeletion = false
