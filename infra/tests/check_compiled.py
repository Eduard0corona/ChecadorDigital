#!/usr/bin/env python3
"""Aserciones sobre el ARM compilado de infra/ que el linter y PSRule no ven (BLK-F0-008; ADR-003, 05 §5.6).

La garantía WORM de los anclajes depende de que el contenedor `anchors` lleve su política de inmutabilidad, de que el
grupo tenga su lock y de que solo la identidad del Worker pueda escribir en él (05 §5.6). Un nombre de propiedad mal escrito en un objeto que pasa a un módulo podría perderse sin error, así
que esto revisa la plantilla compilada de anchor/main.bicep y los parámetros de prod.

Uso:
  python3 infra/tests/check_compiled.py anchor-template <archivo.json>   # az bicep build --file infra/anchor/main.bicep
  python3 infra/tests/check_compiled.py anchor-prod-params <archivo.json> # az bicep build-params ... prod.bicepparam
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


CHECKS = {"anchor-template": check_anchor_template, "anchor-prod-params": check_anchor_prod_params}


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
