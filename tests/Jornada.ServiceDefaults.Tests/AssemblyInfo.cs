// The platform meter and activity source are process-wide statics and the raw-schema checks of PRV-002 must not see other
// hosts' pipelines rewriting the shared Activity objects. The whole assembly is a few seconds long: one collection per assembly
// makes every test run sequentially.
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]
