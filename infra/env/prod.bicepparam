// prod: se despliega en BLK-F1-034. El límite de ingesta es el doble del volumen del piloto (05 §21: ~2 GB/día).
using '../main.bicep'

param environmentName = 'prod'
param logDailyQuotaGb = '4'
param registrySku = 'Standard'
param protectFromDeletion = true
