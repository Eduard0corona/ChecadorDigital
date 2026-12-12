#!/usr/bin/env python3
"""Aserciones sobre el ARM compilado de infra/ que el linter y PSRule no ven (BLK-F0-008; ADR-003, 05 §5.6).

La garantía WORM de los anclajes depende de que el contenedor `anchors` lleve su política de inmutabilidad, de que el
grupo tenga su lock y de que solo la identidad del Worker pueda escribir en él (05 §5.6). Un nombre de propiedad mal escrito en un objeto que pasa a un módulo podría perderse sin error, así
que esto revisa la plantilla compilada de anchor/main.bicep y los parámetros de prod.

También revisa la política del WAF de Application Gateway en la plantilla del entorno: que acepte los tamaños del contrato
(07 §1.1), que no bloquee la selfie y que sus registros no guarden el contenido de las solicitudes (invariante 9). Y la regla
de ciclo de vida del contenedor `exports`: que borre cada archivo de una exportación el día después de que vence, nunca antes
(05 §11.4, SEC-035).

Uso:
  python3 infra/tests/check_compiled.py anchor-template <archivo.json>   # az bicep build --file infra/anchor/main.bicep
  python3 infra/tests/check_compiled.py anchor-prod-params <archivo.json> # az bicep build-params ... prod.bicepparam
  python3 infra/tests/check_compiled.py gateway-waf <archivo.json>       # az bicep build --file infra/main.bicep
  python3 infra/tests/check_compiled.py exports-lifecycle <archivo.json> # az bicep build --file infra/main.bicep
Salida: 0 = se cumple; 1 = no se cumple (con el motivo).
"""
from __future__ import annotations

import json
import re
import sys

TEN_YEARS_IN_DAYS = 3653  # 10 × 365 más 3 días bisiestos como máximo
LOCKED_CONDITION = "[not(parameters('immutabilityPolicyLocked'))]"
WRITER_ROLE = "Storage Blob Data Contributor"
READER_ROLE = "Storage Blob Data Reader"
WORKER_IDENTITY_PREFIX = "id-jornada-worker-"
IDENTITY_TYPE = "Microsoft.ManagedIdentity/userAssignedIdentities"
# 07 §1.1: la selfie (PUT image/jpeg, sin multipart) llega hasta 2 MB, y es el cuerpo más grande que pasa por el gateway.
CONTRACT_MAX_BODY_KB = 2048
# Lo que los registros del WAF borran de cada solicitud: argumentos, cuerpo, cookies y el token.
SCRUBBED_EVERYTHING = {"RequestArgNames", "RequestPostArgNames", "RequestJSONArgNames", "RequestCookieNames"}
# 05 §11.4: cada archivo de una exportación vale 7 días desde que se escribe; la regla lo borra el día 8.
EXPORT_FILE_DAYS = 7
SYMBOLIC_REFERENCE = re.compile(r"\[reference\('([A-Za-z_][A-Za-z0-9_]*)'\)\.principalId\]")


def _resources(template: dict) -> list[dict]:
    """Los recursos de nivel superior: una lista o, con nombres simbólicos (languageVersion 2.0), un objeto."""
    resources = template.get("resources", [])
    values = resources.values() if isinstance(resources, dict) else resources
    return [resource for resource in values if isinstance(resource, dict)]


def check_anchor_template(template: dict) -> None:
    """La plantilla de la cuenta WORM declara, en su nivel superior, la política de inmutabilidad del contenedor anchors
    con el periodo de retentionDays, y el lock CanNotDelete del grupo. Un recurso anidado en otro módulo no cuenta: la
    política es un recurso nativo para no depender de cómo un módulo intermedio la traduzca."""
    policies = [
        resource for resource in _resources(template)
        if resource.get("type") == "Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies"
    ]
    if len(policies) != 1:
        raise AssertionError(f"se esperaba una política de inmutabilidad de nivel superior; hay {len(policies)}")
    policy = policies[0]
    name = json.dumps(policy.get("name", ""))
    if "anchors" not in name:
        raise AssertionError(f"la política de inmutabilidad no es la del contenedor anchors: {name}")
    period = policy.get("properties", {}).get("immutabilityPeriodSinceCreationInDays")
    if period != "[parameters('retentionDays')]":
        raise AssertionError(f"el periodo de la política no es retentionDays: {period!r}")
    # La única condición admitida: dejar de declararla cuando el pipeline ya la bloqueó (un PUT sobre una política
    # bloqueada falla), con el parámetro en false por omisión.
    if "condition" in policy:
        if policy["condition"] != LOCKED_CONDITION:
            raise AssertionError(f"la política de inmutabilidad solo puede depender de que ya esté bloqueada: {policy['condition']!r}")
        default = template.get("parameters", {}).get("immutabilityPolicyLocked", {}).get("defaultValue")
        if default is not False:
            raise AssertionError(f"immutabilityPolicyLocked debe valer false por omisión, no {default!r}")
    locks = [
        resource for resource in _resources(template)
        if resource.get("type") == "Microsoft.Authorization/locks"
        and resource.get("properties", {}).get("level") == "CanNotDelete"
    ]
    if not locks:
        raise AssertionError("el grupo de la cuenta WORM no tiene un lock CanNotDelete")
    check_anchor_writer(template)


def _anchor_container_roles(template: dict) -> list:
    """Los roles del contenedor anchors, tal como la plantilla los pasa al módulo de la cuenta."""
    containers = []
    for resource in _resources(template):
        if resource.get("type") != "Microsoft.Resources/deployments":
            continue
        value = resource.get("properties", {}).get("parameters", {}).get("containers", {}).get("value")
        if isinstance(value, list):
            containers.extend(container for container in value if isinstance(container, dict) and container.get("name") == "anchors")
    if len(containers) != 1:
        raise AssertionError(f"se esperaba un contenedor anchors en la plantilla; hay {len(containers)}")
    roles = containers[0].get("roleAssignments")
    if not isinstance(roles, list):
        raise AssertionError(f"los roles del contenedor anchors no son una lista literal: {roles!r}")
    return roles


def _is_worker_identity(principal: object, template: dict) -> bool:
    """La expresión lee el principalId de la identidad del Worker: por su nombre o, con nombres simbólicos, por el recurso
    existing que la nombra."""
    if not isinstance(principal, str) or not principal.endswith(".principalId]"):
        return False
    match = SYMBOLIC_REFERENCE.fullmatch(principal)
    if match is None:
        return f"'{WORKER_IDENTITY_PREFIX}" in principal
    resources = template.get("resources", {})
    target = resources.get(match.group(1)) if isinstance(resources, dict) else None
    return (
        isinstance(target, dict)
        and target.get("type") == IDENTITY_TYPE
        and target.get("existing") is True
        and f"'{WORKER_IDENTITY_PREFIX}" in json.dumps(target.get("name", ""))
    )


def check_anchor_writer(template: dict) -> None:
    """Solo la identidad del Worker escribe en anchors (Storage Blob Data Contributor); cualquier otro rol que no sea de
    lectura, o un escritor distinto, falla (05 §5.6: el DBA y los operadores no tienen rol de escritura)."""
    writers = [role for role in _anchor_container_roles(template) if not (isinstance(role, dict) and role.get("roleDefinitionIdOrName") == READER_ROLE)]
    if len(writers) != 1:
        raise AssertionError(f"el contenedor anchors debe tener exactamente un rol de escritura; tiene {len(writers)}: {writers!r}")
    writer = writers[0]
    if not isinstance(writer, dict) or writer.get("roleDefinitionIdOrName") != WRITER_ROLE:
        raise AssertionError(f"el único rol de escritura de anchors debe ser {WRITER_ROLE}: {writer!r}")
    if not _is_worker_identity(writer.get("principalId"), template):
        raise AssertionError(f"el escritor de anchors no es la identidad del Worker: {writer.get('principalId')!r}")


def check_anchor_prod_params(compiled: dict) -> None:
    """La política de prod cubre 10 años de calendario, y el archivo no la da por bloqueada."""
    parameters = json.loads(compiled["parametersJson"])["parameters"] if "parametersJson" in compiled else compiled["parameters"]
    days = parameters["retentionDays"]["value"]
    if days < TEN_YEARS_IN_DAYS:
        raise AssertionError(f"retentionDays de prod es {days}: 10 años de calendario son hasta {TEN_YEARS_IN_DAYS} días")
    # Con true, un despliegue nuevo de prod no crearía la política: solo el pipeline lo fija, tras comprobar el bloqueo.
    if parameters.get("immutabilityPolicyLocked", {}).get("value") is True:
        raise AssertionError("immutabilityPolicyLocked no se fija en el .bicepparam: lo pasa el pipeline tras comprobar el bloqueo")


def _nested_parameters(template: dict):
    """Los parámetros de cada despliegue anidado, a cualquier profundidad."""
    for resource in _resources(template):
        if resource.get("type") != "Microsoft.Resources/deployments":
            continue
        properties = resource.get("properties", {})
        yield properties.get("parameters", {})
        nested = properties.get("template")
        if isinstance(nested, dict):
            yield from _nested_parameters(nested)


def check_gateway_waf(template: dict) -> None:
    """La política del WAF: Prevención; acepta el cuerpo más grande del contrato; no bloquea image/jpeg (920420), y sus
    registros borran argumentos, cuerpo, cookies y la cabecera Authorization."""
    policies = [
        parameters["policySettings"]["value"]
        for parameters in _nested_parameters(template)
        if isinstance(parameters.get("policySettings"), dict) and isinstance(parameters["policySettings"].get("value"), dict)
    ]
    if len(policies) != 1:
        raise AssertionError(f"se esperaba una política del WAF en la plantilla; hay {len(policies)}")
    settings = policies[0]
    if settings.get("mode") != "Prevention" or settings.get("state") != "Enabled":
        raise AssertionError(f"el WAF debe estar activo en Prevención: {settings.get('state')!r}, {settings.get('mode')!r}")
    size = settings.get("maxRequestBodySizeInKb")
    if not isinstance(size, int) or size < CONTRACT_MAX_BODY_KB:
        raise AssertionError(f"maxRequestBodySizeInKb es {size!r}: el contrato acepta cuerpos de hasta {CONTRACT_MAX_BODY_KB} KB (07 §1.1)")
    scrubbing = settings.get("logScrubbing", {})
    if not isinstance(scrubbing, dict) or scrubbing.get("state") != "Enabled":
        raise AssertionError("los registros del WAF deben borrar el contenido de las solicitudes (logScrubbing)")
    rules = [rule for rule in scrubbing.get("scrubbingRules", []) if isinstance(rule, dict) and rule.get("state", "Enabled") == "Enabled"]
    everything = {rule.get("matchVariable") for rule in rules if rule.get("selectorMatchOperator") == "EqualsAny"}
    if not SCRUBBED_EVERYTHING <= everything:
        raise AssertionError(f"logScrubbing no borra todo de: {sorted(SCRUBBED_EVERYTHING - everything)}")
    authorization = any(
        rule.get("matchVariable") == "RequestHeaderNames"
        and (rule.get("selectorMatchOperator") == "EqualsAny" or str(rule.get("selector", "")).lower() == "authorization")
        for rule in rules
    )
    if not authorization:
        raise AssertionError("logScrubbing no borra la cabecera Authorization")
    managed = [
        parameters["managedRules"]["value"]
        for parameters in _nested_parameters(template)
        if isinstance(parameters.get("managedRules"), dict) and isinstance(parameters["managedRules"].get("value"), dict)
    ]
    disabled = {
        str(rule.get("ruleId"))
        for rules in managed
        for rule_set in rules.get("managedRuleSets", [])
        for group in rule_set.get("ruleGroupOverrides", [])
        for rule in group.get("rules", [])
        if rule.get("state") == "Disabled"
    }
    if "920420" not in disabled:
        raise AssertionError("la regla 920420 bloquea image/jpeg: la selfie del contrato nunca llegaría (07, D18)")


def check_exports_lifecycle(template: dict) -> None:
    """La regla de ciclo de vida de `exports`: una sola, que borra cada blob después de los 7 días del archivo y a más tardar el
    día 8, y que el módulo de la cuenta lleva a su política (managementPolicyRules) con el prefijo del contenedor."""
    rule_sets = [
        parameters["deleteAfterRules"]["value"]
        for parameters in _nested_parameters(template)
        if isinstance(parameters.get("deleteAfterRules"), dict) and isinstance(parameters["deleteAfterRules"].get("value"), list)
    ]
    if len(rule_sets) != 1:
        raise AssertionError(f"se esperaba una lista de reglas de ciclo de vida para la cuenta de Storage; hay {len(rule_sets)}")
    exports = [rule for rule in rule_sets[0] if isinstance(rule, dict) and rule.get("container") == "exports"]
    if len(exports) != 1:
        raise AssertionError(f"se esperaba una regla de ciclo de vida para exports; hay {len(exports)}")
    days = exports[0].get("deleteAfterDays")
    if not isinstance(days, int) or isinstance(days, bool) or not EXPORT_FILE_DAYS < days <= EXPORT_FILE_DAYS + 1:
        raise AssertionError(
            f"deleteAfterDays de exports es {days!r}: debe borrar después de los {EXPORT_FILE_DAYS} días del archivo y a más tardar el día"
            f" {EXPORT_FILE_DAYS + 1} (05 §11.4)"
        )
    mapped = [
        json.dumps(parameters["managementPolicyRules"])
        for parameters in _nested_parameters(template)
        if isinstance(parameters.get("managementPolicyRules"), dict)
    ]
    if not any(
        all(part in text for part in ("deleteAfterRules", "daysAfterCreationGreaterThan", "deleteAfterDays", "prefixMatch", ".container"))
        for text in mapped
    ):
        raise AssertionError("el módulo de la cuenta no lleva las reglas a managementPolicyRules (borrado por días desde la creación, con prefijo)")


CHECKS = {
    "anchor-template": check_anchor_template,
    "anchor-prod-params": check_anchor_prod_params,
    "gateway-waf": check_gateway_waf,
    "exports-lifecycle": check_exports_lifecycle,
}


def main(argv: list[str]) -> int:
    if len(argv) != 3 or argv[1] not in CHECKS:
        print(__doc__)
        return 2
    with open(argv[2], encoding="utf-8") as handle:
        document = json.load(handle)
    try:
        CHECKS[argv[1]](document)
    except (AssertionError, KeyError, TypeError, ValueError) as exc:
        print(f"FALLA ({argv[1]}): {exc}")
        return 1
    print(f"OK ({argv[1]})")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
