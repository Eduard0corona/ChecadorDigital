#!/usr/bin/env python3
"""Despliegue de la infraestructura de Checador Digital (BLK-F0-008 parte 8c; ADR-016, 05 §18.2). Lo llama cd-infra.yml.

Subcomandos:
  login                       inicia sesión en Azure con el token OIDC de GitHub Actions (sin secretos ni actions de terceros)
  policy [--what-if]          las políticas de mg-jornada (infra/policy), antes que los entornos
  what-if --environment ENV   la vista previa de main.bicep y anchor/main.bicep del entorno, como texto
  deploy --environment ENV    los deployment stacks del entorno y de la cuenta WORM; en prod, --lock-worm bloquea la política

Lo que el script decide por el pipeline, para que un despliegue de infraestructura no rompa nada:
  - la etiqueta de las imágenes de cada slot es la que ya está desplegada en él (JORNADA_IMAGE_TAG en producción,
    JORNADA_STAGING_IMAGE_TAG en staging), no una nueva: cambiar la versión de las apps es trabajo de cd-backend, y el slot
    staging guarda la versión del rollback. Sin apps todavía, `bootstrap`;
  - la política de inmutabilidad de la cuenta WORM se da por bloqueada (JORNADA_WORM_POLICY_LOCKED) solo si Azure dice que
    lo está: una política bloqueada no acepta otro PUT, y la plantilla deja de declararla;
  - el bloqueo en prod solo ocurre si la política cubre 10 años de calendario (3653 días) y sigue desbloqueada.

Cada llamada a `az` va como lista de argumentos, sin shell. Solo biblioteca estándar.
"""
from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import urllib.request
from dataclasses import dataclass
from pathlib import Path
from typing import Callable, Sequence

REPO = Path(__file__).resolve().parents[2]
ENVIRONMENTS = ("dev", "staging", "prod")
LOCATION = "mexicocentral"
MANAGEMENT_GROUP = "mg-jornada"
BOOTSTRAP_TAG = "bootstrap"
TEN_YEARS_IN_DAYS = 3653
# Una etiqueta de imagen válida (las reglas de Docker): nada más llega a la configuración de las apps.
IMAGE_TAG = re.compile(r"^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$")
# Lo que los .bicepparam de infra/env/ leen del entorno de GitHub (además de JORNADA_IMAGE_TAG, que pone este script).
REQUIRED_SETTINGS = ("JORNADA_SQL_ADMIN_GROUP_OBJECT_ID", "JORNADA_BUDGET_START_DATE", "JORNADA_BUDGET_CONTACT_EMAIL")
TAGS = ("app=jornada", "managedBy=bicep", "dataResidency=mexicocentral")


class DeployError(RuntimeError):
    """Una condición que detiene el despliegue, con un motivo legible."""


@dataclass(frozen=True)
class Result:
    returncode: int
    stdout: str
    stderr: str


Runner = Callable[[Sequence[str], dict[str, str] | None], Result]


def run_az(args: Sequence[str], extra_env: dict[str, str] | None = None) -> Result:
    """Corre `az` con una lista de argumentos (sin shell) y devuelve su salida."""
    env = dict(os.environ)
    if extra_env:
        env.update(extra_env)
    completed = subprocess.run(["az", *args], capture_output=True, text=True, env=env, check=False)
    return Result(completed.returncode, completed.stdout, completed.stderr)


class Azure:
    """Las operaciones de `az` que usa el despliegue, sobre un runner que las pruebas sustituyen."""

    def __init__(self, runner: Runner = run_az) -> None:
        self._runner = runner

    def call(self, *args: str, env: dict[str, str] | None = None) -> str:
        result = self._runner(list(args), env)
        if result.returncode != 0:
            raise DeployError(f"az {' '.join(args[:3])} falló ({result.returncode}): {result.stderr.strip()[:2000]}")
        return result.stdout

    def json(self, *args: str, env: dict[str, str] | None = None):
        output = self.call(*args, "--output", "json", env=env)
        return json.loads(output) if output.strip() else None

    def group_exists(self, group: str) -> bool:
        return self.call("group", "exists", "--name", group).strip().lower() == "true"

    def resource_names(self, group: str, resource_type: str) -> list[str]:
        if not self.group_exists(group):
            return []
        names = self.json("resource", "list", "--resource-group", group, "--resource-type", resource_type, "--query", "[].name")
        return [name for name in names or [] if isinstance(name, str)]


def environment_group(environment: str) -> str:
    return f"rg-jornada-{environment}-mxc"


def anchor_group(environment: str) -> str:
    return f"rg-jornada-anchor-{environment}-mxc"


def anchor_account(environment: str, name_suffix: str) -> str:
    return f"stjornadaanchor{environment}{name_suffix}"


def check_environment(environment: str) -> None:
    if environment not in ENVIRONMENTS:
        raise DeployError(f"entorno desconocido: {environment!r} (dev, staging o prod)")


def check_settings(environ: dict[str, str]) -> None:
    missing = [name for name in REQUIRED_SETTINGS if not environ.get(name, "").strip()]
    if missing:
        raise DeployError(f"faltan variables del entorno de GitHub: {', '.join(missing)} (infra/README.md)")


def _image_tag(app: str, image: str, expected_repository: str) -> str:
    """La etiqueta de `DOCKER|<registro del entorno>/jornada-api:<etiqueta>`; cualquier otra cosa detiene el despliegue.

    Una referencia por digest (`@sha256:`) se rechaza: la plantilla arma `repositorio:etiqueta`, y con el digest armaría una
    etiqueta que no existe en el registro. Si cd-backend despliega por digest, la plantilla tiene que recibir la referencia
    completa. Un registro o un repositorio distintos del esperado tampoco pasan."""
    reference = image.split("|", 1)[1] if image.upper().startswith("DOCKER|") else ""
    repository, _, tag = reference.rpartition(":")
    if "@" in reference:
        raise DeployError(f"{app} está desplegada por digest ({image!r}): la plantilla solo conserva etiquetas")
    if repository != expected_repository or not IMAGE_TAG.fullmatch(tag):
        raise DeployError(f"no se pudo leer la etiqueta desplegada de {app}: {image!r} (se esperaba {expected_repository}:<etiqueta>)")
    return tag


def deployed_image_tags(azure: Azure, environment: str, name_suffix: str = "") -> dict[str, str]:
    """Las etiquetas que tiene desplegadas la Api del entorno, por slot: producción y staging. Cada slot conserva la suya,
    porque después de un swap staging guarda la versión anterior (el rollback) y durante un despliegue de cd-backend la
    nueva. `bootstrap` donde la app o el slot todavía no existen."""
    group = environment_group(environment)
    app = f"app-jornada-api-{environment}"
    expected = f"acrjornada{environment}{name_suffix}.azurecr.io/jornada-api"
    tags = {"JORNADA_IMAGE_TAG": BOOTSTRAP_TAG, "JORNADA_STAGING_IMAGE_TAG": BOOTSTRAP_TAG}
    if app not in azure.resource_names(group, "Microsoft.Web/sites"):
        return tags
    show = ("webapp", "config", "show", "--name", app, "--resource-group", group, "--query", "linuxFxVersion", "--output", "tsv")
    tags["JORNADA_IMAGE_TAG"] = _image_tag(app, azure.call(*show).strip(), expected)
    slots = azure.json("webapp", "deployment", "slot", "list", "--name", app, "--resource-group", group, "--query", "[].name")
    if any(isinstance(name, str) and name.rsplit("/", 1)[-1] == "staging" for name in slots or []):
        tags["JORNADA_STAGING_IMAGE_TAG"] = _image_tag(f"{app}/staging", azure.call(*show, "--slot", "staging").strip(), expected)
    return tags


def worm_policy(azure: Azure, environment: str, name_suffix: str) -> dict | None:
    """La política de inmutabilidad del contenedor anchors, o None si la cuenta WORM o el contenedor todavía no existen.

    Sin contenedor no hay política bloqueada, así que None (desbloqueada) es seguro, y el stack siguiente crea lo que falta:
    un primer despliegue que dejó la cuenta sin el contenedor no atora al pipeline."""
    group = anchor_group(environment)
    account = anchor_account(environment, name_suffix)
    if account not in azure.resource_names(group, "Microsoft.Storage/storageAccounts"):
        return None
    containers = azure.json("storage", "container-rm", "list", "--storage-account", account, "--resource-group", group,
                            "--query", "[].name")
    if "anchors" not in (containers or []):
        return None
    policy = azure.json(
        "storage", "container", "immutability-policy", "show",
        "--account-name", account, "--container-name", "anchors", "--resource-group", group,
    )
    return policy if isinstance(policy, dict) else None


def is_locked(policy: dict | None) -> bool:
    return isinstance(policy, dict) and str(policy.get("state", "")).lower() == "locked"


def stack_args(name: str, group: str, template: str, parameters: str, deny_mode: str) -> list[str]:
    return [
        "stack", "group", "create",
        "--name", name,
        "--resource-group", group,
        "--template-file", str(REPO / template),
        "--parameters", str(REPO / parameters),
        # Un recurso que deja la plantilla se suelta, no se borra: nada probatorio se pierde por un cambio de plantilla.
        "--action-on-unmanage", "detachAll",
        "--deny-settings-mode", deny_mode,
        "--yes",
        "--output", "none",
    ]


def create_group(azure: Azure, group: str, environment: str) -> None:
    azure.call("group", "create", "--name", group, "--location", LOCATION, "--tags", *TAGS, f"environment={environment}",
               "--output", "none")


def deploy(azure: Azure, environment: str, name_suffix: str, lock_worm: bool, environ: dict[str, str]) -> list[str]:
    """Despliega el entorno y su cuenta WORM con deployment stacks. Devuelve lo que hizo, para el resumen del job."""
    check_environment(environment)
    check_settings(environ)
    if lock_worm and environment != "prod":
        raise DeployError("la política WORM solo se bloquea en prod (ADR-003, 05 §5.6)")
    done: list[str] = []

    tags = deployed_image_tags(azure, environment, name_suffix)
    group = environment_group(environment)
    create_group(azure, group, environment)
    # denyDelete y no denyWriteAndDelete: cd-backend escribe la configuración de las apps (imagen de cada slot).
    azure.call(*stack_args(f"stack-jornada-{environment}", group, "infra/main.bicep", f"infra/env/{environment}.bicepparam",
                           "denyDelete"), env=tags)
    done.append(f"{group}: stack-jornada-{environment} (imágenes desplegadas: {tags['JORNADA_IMAGE_TAG']} en producción, "
                f"{tags['JORNADA_STAGING_IMAGE_TAG']} en staging)")

    locked = is_locked(worm_policy(azure, environment, name_suffix))
    group = anchor_group(environment)
    create_group(azure, group, environment)
    # La cuenta WORM no la escribe nadie más que el stack (el Worker escribe datos, no recursos): denyWriteAndDelete.
    azure.call(*stack_args(f"stack-jornada-anchor-{environment}", group, "infra/anchor/main.bicep",
                           f"infra/anchor/env/{environment}.bicepparam", "denyWriteAndDelete"),
               env={"JORNADA_WORM_POLICY_LOCKED": "true" if locked else "false"})
    done.append(f"{group}: stack-jornada-anchor-{environment} (política WORM {'bloqueada' if locked else 'sin bloquear'})")

    if lock_worm:
        done.append(lock_worm_policy(azure, environment, name_suffix))
    return done


def lock_worm_policy(azure: Azure, environment: str, name_suffix: str) -> str:
    """Bloquea la política de inmutabilidad de prod si cubre 10 años de calendario. El bloqueo no tiene vuelta atrás."""
    policy = worm_policy(azure, environment, name_suffix)
    if policy is None:
        raise DeployError("la cuenta WORM no existe: no hay política que bloquear")
    if is_locked(policy):
        return "la política WORM ya estaba bloqueada"
    days = policy.get("immutabilityPeriodSinceCreationInDays")
    if not isinstance(days, int) or days < TEN_YEARS_IN_DAYS:
        raise DeployError(f"la política WORM cubre {days!r} días: 10 años de calendario son {TEN_YEARS_IN_DAYS} (ADR-003)")
    etag = policy.get("etag")
    if not isinstance(etag, str) or not etag:
        raise DeployError("la política WORM no trae etag: no se bloquea a ciegas")
    azure.call(
        "storage", "container", "immutability-policy", "lock",
        "--account-name", anchor_account(environment, name_suffix), "--container-name", "anchors",
        "--resource-group", anchor_group(environment), "--if-match", etag, "--output", "none",
    )
    return f"política WORM bloqueada ({days} días)"


def what_if(azure: Azure, environment: str, name_suffix: str, environ: dict[str, str]) -> str:
    """La vista previa de las dos plantillas del entorno, como texto para el comentario del PR."""
    check_environment(environment)
    check_settings(environ)
    sections = []
    group = environment_group(environment)
    if azure.group_exists(group):
        tags = deployed_image_tags(azure, environment, name_suffix)
        sections.append(f"### {group}\n\n" + azure.call(
            "deployment", "group", "what-if", "--resource-group", group,
            "--template-file", str(REPO / "infra/main.bicep"),
            "--parameters", str(REPO / f"infra/env/{environment}.bicepparam"), "--no-pretty-print",
            "--result-format", "ResourceIdOnly", env=tags))
    else:
        sections.append(f"### {group}\n\nEl grupo todavía no existe: el primer despliegue crea todo.")
    group = anchor_group(environment)
    if azure.group_exists(group):
        locked = is_locked(worm_policy(azure, environment, name_suffix))
        sections.append(f"### {group}\n\n" + azure.call(
            "deployment", "group", "what-if", "--resource-group", group,
            "--template-file", str(REPO / "infra/anchor/main.bicep"),
            "--parameters", str(REPO / f"infra/anchor/env/{environment}.bicepparam"), "--no-pretty-print",
            "--result-format", "ResourceIdOnly", env={"JORNADA_WORM_POLICY_LOCKED": "true" if locked else "false"}))
    else:
        sections.append(f"### {group}\n\nEl grupo todavía no existe: el primer despliegue crea todo.")
    return "\n\n".join(sections)


def policy(azure: Azure, preview: bool) -> str:
    """Las políticas de mg-jornada: vista previa o despliegue."""
    action = "what-if" if preview else "create"
    args = [
        "deployment", "mg", action,
        "--management-group-id", MANAGEMENT_GROUP,
        "--location", LOCATION,
        "--name", "policy-jornada",
        "--template-file", str(REPO / "infra/policy/main.bicep"),
        "--parameters", str(REPO / "infra/policy/mg-jornada.bicepparam"),
    ]
    args += ["--no-pretty-print", "--result-format", "ResourceIdOnly"] if preview else ["--output", "none"]
    output = azure.call(*args)
    return output if preview else f"{MANAGEMENT_GROUP}: políticas desplegadas"


def federated_token(environ: dict[str, str], opener=urllib.request.urlopen) -> str:
    """El token OIDC de GitHub Actions para Entra ID (permiso id-token: write del job)."""
    url = environ.get("ACTIONS_ID_TOKEN_REQUEST_URL", "")
    request_token = environ.get("ACTIONS_ID_TOKEN_REQUEST_TOKEN", "")
    if not url.startswith("https://") or not request_token:
        raise DeployError("el job no tiene permiso id-token: write")
    request = urllib.request.Request(
        f"{url}&audience=api://AzureADTokenExchange", headers={"Authorization": f"bearer {request_token}"}
    )
    with opener(request, timeout=30) as response:  # noqa: S310 (https comprobado arriba)
        value = json.load(response).get("value")
    if not isinstance(value, str) or not value:
        raise DeployError("GitHub no entregó el token OIDC")
    return value


def login(azure: Azure, environ: dict[str, str], opener=urllib.request.urlopen) -> str:
    """Inicia sesión con el token OIDC. El token va como argumento de `az` y nunca se imprime."""
    settings = {name: environ.get(name, "").strip() for name in ("AZURE_CLIENT_ID", "AZURE_TENANT_ID")}
    missing = [name for name, value in settings.items() if not value]
    if missing:
        raise DeployError(f"faltan variables del entorno de GitHub: {', '.join(missing)}")
    token = federated_token(environ, opener)
    azure.call("login", "--service-principal", "--username", settings["AZURE_CLIENT_ID"], "--tenant",
               settings["AZURE_TENANT_ID"], "--federated-token", token, "--allow-no-subscriptions", "--output", "none")
    subscription = environ.get("AZURE_SUBSCRIPTION_ID", "").strip()
    if subscription:
        azure.call("account", "set", "--subscription", subscription)
    return "sesión iniciada en Azure con OIDC"


def main(argv: Sequence[str] | None = None, azure: Azure | None = None, environ: dict[str, str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("login")
    policy_parser = commands.add_parser("policy")
    policy_parser.add_argument("--what-if", action="store_true")
    for name in ("what-if", "deploy"):
        command = commands.add_parser(name)
        command.add_argument("--environment", required=True, choices=ENVIRONMENTS)
        command.add_argument("--name-suffix", default="", help="el nameSuffix de los .bicepparam, si se usa")
        if name == "deploy":
            command.add_argument("--lock-worm", action="store_true", help="solo prod: bloquea la política WORM")
    args = parser.parse_args(argv)
    azure = azure or Azure()
    environ = dict(os.environ) if environ is None else environ
    try:
        if args.command == "login":
            print(login(azure, environ))
        elif args.command == "policy":
            print(policy(azure, args.what_if))
        elif args.command == "what-if":
            print(what_if(azure, args.environment, args.name_suffix, environ))
        else:
            for line in deploy(azure, args.environment, args.name_suffix, args.lock_worm, environ):
                print(line)
    except DeployError as error:
        print(f"::error::{error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
