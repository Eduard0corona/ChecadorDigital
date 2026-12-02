#!/usr/bin/env python3
"""Aserciones sobre el ARM compilado de infra/ que el linter y PSRule no ven (BLK-F0-008; ADR-003, 05 §5.6).

La garantía WORM de los anclajes depende de que el contenedor `anchors` lleve su política de inmutabilidad y de que el
grupo tenga su lock. Un nombre de propiedad mal escrito en un objeto que pasa a un módulo podría perderse sin error, así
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


def _anchor_deployment(template: dict) -> dict:
    deployments = [
        resource for resource in template.get("resources", {}).values() if isinstance(resource, dict)
        and resource.get("type") == "Microsoft.Resources/deployments" and "containers" in resource.get("properties", {}).get("parameters", {})
    ] if isinstance(template.get("resources"), dict) else [
        resource for resource in template.get("resources", [])
        if resource.get("type") == "Microsoft.Resources/deployments" and "containers" in resource.get("properties", {}).get("parameters", {})
    ]
    if len(deployments) != 1:
        raise AssertionError(f"se esperaba un despliegue de la cuenta WORM con el parámetro containers; hay {len(deployments)}")
    return deployments[0]


def check_anchor_template(template: dict) -> None:
    """El contenedor anchors lleva immutabilityPolicy con el periodo de retentionDays, y el grupo, un lock CanNotDelete."""
    containers = _anchor_deployment(template)["properties"]["parameters"]["containers"]["value"]
    # Bicep compila el arreglo como JSON o, si lleva expresiones, como una sola expresión de ARM en una cadena.
    text = containers if isinstance(containers, str) else json.dumps(containers)
    # Cada nombre exacto, entre comillas: "immutabilityPolicyProperties" no es "immutabilityPolicy".
    for name in ("anchors", "immutabilityPolicy", "immutabilityPeriodSinceCreationInDays"):
        if not re.search(rf"[\"']{name}[\"']", text):
            raise AssertionError(f"el contenedor de la cuenta WORM no tiene «{name}»: {text[:400]}")
    if "parameters('retentionDays')" not in text:
        raise AssertionError(f"la política del contenedor no toma retentionDays: {text[:400]}")
    resources = template.get("resources")
    values = resources.values() if isinstance(resources, dict) else resources
    locks = [
        resource for resource in values
        if isinstance(resource, dict) and resource.get("type") == "Microsoft.Authorization/locks"
        and resource.get("properties", {}).get("level") == "CanNotDelete"
    ]
    if not locks:
        raise AssertionError("el grupo de la cuenta WORM no tiene un lock CanNotDelete")


def check_anchor_prod_params(compiled: dict) -> None:
    """La política de prod cubre 10 años de calendario."""
    parameters = json.loads(compiled["parametersJson"])["parameters"] if "parametersJson" in compiled else compiled["parameters"]
    days = parameters["retentionDays"]["value"]
    if days < TEN_YEARS_IN_DAYS:
        raise AssertionError(f"retentionDays de prod es {days}: 10 años de calendario son hasta {TEN_YEARS_IN_DAYS} días")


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
