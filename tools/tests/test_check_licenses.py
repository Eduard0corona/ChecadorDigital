"""Autopruebas de tools/check_licenses.py (política de licencias permisivas)."""
import json
import unittest

from _support import GPL_TEXT, MIT_TEXT, TempRepoTestCase, load_tool, run_tool, write, write_assets, write_nuspec

PROJECT = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>'


def expression(spdx: str) -> str:
    return f'<license type="expression">{spdx}</license>'


class PolicyTests(TempRepoTestCase):
    def setUp(self) -> None:
        super().setUp()
        self.tool = load_tool("check_licenses.py")
        self.policy = self.tool.load_policy(self.tool.DEFAULT_POLICY)

    def verdict(self, text: str) -> bool:
        return self.tool.evaluate_license(text, self.policy).ok

    def test_default_policy_allows_the_permissive_families(self):
        for spdx in ("MIT", "Apache-2.0", "BSD-2-Clause", "BSD-3-Clause", "ISC", "0BSD", "Unlicense", "CC0-1.0", "Zlib"):
            self.assertTrue(self.verdict(spdx), msg=spdx)

    def test_default_policy_rejects_copyleft_and_unknown(self):
        for text in ("GPL-3.0-only", "GPL-2.0-or-later", "LGPL-3.0-only", "AGPL-3.0-only", "MPL-2.0", "EPL-2.0", "SSPL-1.0",
                     "UNLICENSED", "Unknown", "SEE LICENSE IN LICENSE", "LicenseRef-Proprietary", "BSD", "", "   "):
            self.assertFalse(self.verdict(text), msg=text)

    def test_spdx_expressions(self):
        self.assertTrue(self.verdict("MIT OR GPL-3.0-only"))
        self.assertTrue(self.verdict("(MIT OR Apache-2.0)"))
        self.assertTrue(self.verdict("MIT AND BSD-3-Clause"))
        self.assertFalse(self.verdict("MIT AND GPL-3.0-only"))
        self.assertFalse(self.verdict("GPL-2.0-only OR GPL-3.0-only"))
        self.assertTrue(self.verdict("Apache-2.0 WITH LLVM-exception"))
        self.assertFalse(self.verdict("GPL-2.0-only WITH Classpath-exception-2.0"))
        self.assertTrue(self.verdict("(MIT OR CC0-1.0) AND ISC"))
        self.assertFalse(self.verdict("(MIT OR"))

    def test_case_insensitive_and_aliases(self):
        self.assertTrue(self.verdict("mit"))
        self.assertTrue(self.verdict("Apache 2.0"))
        self.assertTrue(self.verdict("The MIT License"))
        self.assertTrue(self.verdict("(mit or apache-2.0)"))

    def test_culprits_are_reported(self):
        verdict = self.tool.evaluate_license("MIT AND GPL-3.0-only", self.policy)
        self.assertEqual(verdict.culprits, ["GPL-3.0-only"])

    def test_license_text_classifier(self):
        self.assertEqual(self.tool.classify_license_text(MIT_TEXT), "MIT")
        self.assertIsNone(self.tool.classify_license_text(GPL_TEXT))
        self.assertIsNone(self.tool.classify_license_text("Todos los derechos reservados."))
        self.assertIsNone(self.tool.classify_license_text(MIT_TEXT + "\nGNU General Public License v3"))
        # Restricciones de uso añadidas a un texto MIT: no es permisiva (revisión de seguridad).
        self.assertIsNone(self.tool.classify_license_text('"Commons Clause" License Condition v1.0\n' + MIT_TEXT))
        self.assertIsNone(self.tool.classify_license_text(MIT_TEXT + "\nFor non-commercial use only. Commercial use requires a paid license."))
        self.assertIsNone(self.tool.classify_license_text(MIT_TEXT + "\nLicensed under the Business Source License 1.1"))
        bsd4 = ("Redistribution and use in source and binary forms, with or without modification, are permitted. "
                "All advertising materials mentioning features of this software must display an acknowledgement. "
                "Neither the name of the author may be used to endorse products.")
        self.assertIsNone(self.tool.classify_license_text(bsd4))
        bsd3 = ("Redistribution and use in source and binary forms, with or without modification, are permitted. "
                "Neither the name of the author may be used to endorse products.")
        self.assertEqual(self.tool.classify_license_text(bsd3), "BSD-3-Clause")

    def test_license_url_mapping(self):
        self.assertEqual(self.tool.license_from_url("https://licenses.nuget.org/MIT"), "MIT")
        self.assertEqual(self.tool.license_from_url("http://www.apache.org/licenses/LICENSE-2.0"), "Apache-2.0")
        self.assertEqual(self.tool.license_from_url("https://opensource.org/licenses/MIT"), "MIT")
        self.assertIsNone(self.tool.license_from_url("https://aka.ms/deprecateLicenseUrl"))
        self.assertIsNone(self.tool.license_from_url("https://github.com/x/y/blob/main/LICENSE"))

    def test_policy_validation_rejects_incomplete_exceptions(self):
        base = {"allowed": ["MIT"]}
        cases = [
            {"ecosystem": "nuget", "package": "X", "version": "1.0.0", "date": "2026-11-14"},                      # sin justificación
            {"ecosystem": "nuget", "package": "X", "version": "1.*", "justification": "ok", "date": "2026-11-14"},  # comodín
            {"ecosystem": "nuget", "package": "X", "version": "1.0.0", "justification": "ok", "date": "14/11/2026"},
            {"ecosystem": "pip", "package": "X", "version": "1.0.0", "justification": "ok", "date": "2026-11-14"},
            {"ecosystem": "nuget", "package": "X", "justification": "ok", "date": "2026-11-14"},                    # sin versión
        ]
        for exception in cases:
            path = write(self.root, "policy.json", json.dumps({**base, "exceptions": [exception]}))
            with self.assertRaises(self.tool.ToolError, msg=str(exception)):
                self.tool.load_policy(path)

    def test_policy_alias_must_point_to_allowed_license(self):
        path = write(self.root, "policy.json", json.dumps({"allowed": ["MIT"], "aliases": {"gnu": "GPL-3.0-only"}}))
        with self.assertRaises(self.tool.ToolError):
            self.tool.load_policy(path)


class NuGetCliTests(TempRepoTestCase):
    def setUp(self) -> None:
        super().setUp()
        self.cache = self.root / "nuget-cache"
        self.cache.mkdir()
        write(self.root, "src/App/App.csproj", PROJECT)

    def gate(self, *extra: str):
        return run_tool("check_licenses.py", "--ecosystem", "nuget", "--root", str(self.root), *extra)

    def restore(self, libraries: dict) -> None:
        write_assets(self.root / "src/App", self.cache, libraries)

    def test_all_permissive_passes(self):
        write_nuspec(self.cache, "Good.Mit", "1.0.0", license_xml=expression("MIT"))
        write_nuspec(self.cache, "Good.Apache", "2.0.0", license_xml=expression("Apache-2.0"))
        write_nuspec(self.cache, "Good.Url", "1.0.0", url="https://licenses.nuget.org/BSD-3-Clause")
        write_nuspec(self.cache, "Good.File", "1.0.0", license_xml='<license type="file">LICENSE.txt</license>', files={"LICENSE.txt": MIT_TEXT})
        self.restore({"Good.Mit/1.0.0": None, "Good.Apache/2.0.0": None, "Good.Url/1.0.0": None, "Good.File/1.0.0": None})
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("4 paquete(s)", proc.stdout)

    def test_gpl_expression_fails(self):
        write_nuspec(self.cache, "Evil.Gpl", "3.1.0", license_xml=expression("GPL-3.0-only"))
        write_nuspec(self.cache, "Good.Mit", "1.0.0", license_xml=expression("MIT"))
        self.restore({"Evil.Gpl/3.1.0": None, "Good.Mit/1.0.0": None})
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("Evil.Gpl@3.1.0", proc.stdout)
        self.assertIn("GPL-3.0-only", proc.stdout)
        self.assertNotIn("Good.Mit@1.0.0:", proc.stdout)

    def test_unknown_license_never_passes_silently(self):
        write_nuspec(self.cache, "No.License", "1.0.0")
        self.restore({"No.License/1.0.0": None})
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("No.License@1.0.0", proc.stdout)
        self.assertIn("desconocida", proc.stdout)

    def test_license_url_without_expression_is_unknown(self):
        write_nuspec(self.cache, "Old.Style", "1.0.0", url="https://github.com/owner/repo/blob/main/LICENSE")
        self.restore({"Old.Style/1.0.0": None})
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("Old.Style@1.0.0", proc.stdout)
        self.assertIn("licenseUrl", proc.stdout)

    def test_license_file_with_gpl_or_unrecognised_text_fails(self):
        write_nuspec(self.cache, "File.Gpl", "1.0.0", license_xml='<license type="file">LICENSE.txt</license>', files={"LICENSE.txt": GPL_TEXT})
        write_nuspec(self.cache, "File.Odd", "1.0.0", license_xml='<license type="file">LICENSE.txt</license>', files={"LICENSE.txt": "Uso interno exclusivamente."})
        self.restore({"File.Gpl/1.0.0": None, "File.Odd/1.0.0": None})
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("File.Gpl@1.0.0", proc.stdout)
        self.assertIn("File.Odd@1.0.0", proc.stdout)

    def test_license_file_cannot_escape_the_package_folder(self):
        write(self.cache, "outside.txt", MIT_TEXT)
        write_nuspec(self.cache, "Sneaky", "1.0.0", license_xml='<license type="file">../../outside.txt</license>')
        self.restore({"Sneaky/1.0.0": None})
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("fuera del paquete", proc.stdout)

    def test_exception_requires_exact_package_and_version(self):
        write_nuspec(self.cache, "Evil.Gpl", "3.1.0", license_xml=expression("GPL-3.0-only"))
        self.restore({"Evil.Gpl/3.1.0": None})
        exception = {"ecosystem": "nuget", "package": "evil.gpl", "version": "3.1.0",
                     "justification": "Uso solo como herramienta de build; aprobado por el dueño.", "date": "2026-11-14"}
        policy = write(self.root, "policy.json", json.dumps({"allowed": ["MIT"], "exceptions": [exception]}))
        proc = self.gate("--policy", str(policy))
        self.assertExit(proc, 0)
        self.assertIn("por excepción", proc.stdout)
        other = write(self.root, "policy-other.json", json.dumps({"allowed": ["MIT"], "exceptions": [{**exception, "version": "3.0.0"}]}))
        proc = self.gate("--policy", str(other))
        self.assertExit(proc, 1)
        self.assertIn("Evil.Gpl@3.1.0", proc.stdout)
        self.assertIn("no se usó", proc.stdout)

    def test_missing_restore_fails_closed(self):
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("dotnet restore", proc.stdout)
        self.assertIn("src/App/App.csproj", proc.stdout)

    def test_package_missing_from_cache_fails_closed(self):
        self.restore({"Ghost.Package/1.0.0": None})
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("Ghost.Package@1.0.0", proc.stdout)
        self.assertIn("caché", proc.stdout)

    def test_project_references_are_not_packages(self):
        write_nuspec(self.cache, "Good.Mit", "1.0.0", license_xml=expression("MIT"))
        write_assets(self.root / "src/App", self.cache, {"Good.Mit/1.0.0": None}, extra_project_libs=["Jornada.Other/1.0.0"])
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("1 paquete(s)", proc.stdout)

    def test_repository_without_dotnet_projects_warns_and_passes(self):
        empty = self.root / "vacio"
        empty.mkdir()
        proc = run_tool("check_licenses.py", "--ecosystem", "nuget", "--root", str(empty))
        self.assertExit(proc, 0)
        self.assertIn("AVISO", proc.stdout)

    def test_project_listed_by_the_solution_in_an_ignored_folder_is_reviewed(self):
        """Regresión de la revisión de seguridad: un proyecto de la solución bajo docs/normative no se omite."""
        write(self.root, "docs/normative/v0.4/Hidden/Hidden.csproj", PROJECT)
        write(self.root, "Jornada.slnx", '<Solution><Project Path="docs/normative/v0.4/Hidden/Hidden.csproj" /></Solution>')
        write_nuspec(self.cache, "Good.Mit", "1.0.0", license_xml=expression("MIT"))
        write_nuspec(self.cache, "Evil.Gpl", "3.1.0", license_xml=expression("GPL-3.0-only"))
        self.restore({"Good.Mit/1.0.0": None})
        proc = self.gate()
        self.assertExit(proc, 1)  # falta el restore del proyecto oculto: falla cerrado
        self.assertIn("docs/normative/v0.4/Hidden/Hidden.csproj", proc.stdout)
        write_assets(self.root / "docs/normative/v0.4/Hidden", self.cache, {"Evil.Gpl/3.1.0": None})
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("Evil.Gpl@3.1.0", proc.stdout)

    def test_project_reachable_only_through_project_reference_is_reviewed(self):
        write(self.root, "src/App/App.csproj",
              '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="..\\Lib\\bin\\Lib.csproj" /></ItemGroup></Project>')
        write(self.root, "src/Lib/bin/Lib.csproj", PROJECT)
        write_nuspec(self.cache, "Good.Mit", "1.0.0", license_xml=expression("MIT"))
        self.restore({"Good.Mit/1.0.0": None})
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("src/Lib/bin/Lib.csproj", proc.stdout)

    def test_same_package_in_two_projects_is_reviewed_once(self):
        write(self.root, "src/Other/Other.csproj", PROJECT)
        write_nuspec(self.cache, "Good.Mit", "1.0.0", license_xml=expression("MIT"))
        write_assets(self.root / "src/App", self.cache, {"Good.Mit/1.0.0": None})
        write_assets(self.root / "src/Other", self.cache, {"Good.Mit/1.0.0": None})
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("1 paquete(s)", proc.stdout)


class NpmCliTests(TempRepoTestCase):
    def gate(self, *extra: str):
        return run_tool("check_licenses.py", "--ecosystem", "npm", "--root", str(self.root), *extra)

    def pnpm_json(self, groups: dict) -> str:
        data = {}
        for license_name, packages in groups.items():
            data[license_name] = [
                {"name": name, "versions": versions, "paths": [f"/x/{name}"], "license": license_name, "author": "a",
                 "homepage": "https://example.invalid", "description": "d"}
                for name, versions in packages.items()
            ]
        return str(write(self.root, "pnpm-licenses.json", json.dumps(data)))

    def test_permissive_output_passes(self):
        path = self.pnpm_json({"ISC": {"semver": ["7.7.2"]}, "Apache-2.0": {"typescript": ["5.9.3"]}, "(MIT OR Apache-2.0)": {"dual": ["1.0.0"]}})
        proc = self.gate("--pnpm-json", path)
        self.assertExit(proc, 0)
        self.assertIn("3 paquete(s)", proc.stdout)

    def test_gpl_fails(self):
        path = self.pnpm_json({"MIT": {"ok-pkg": ["1.0.0"]}, "GPL-3.0": {"copyleft-pkg": ["2.0.0", "2.1.0"]}})
        proc = self.gate("--pnpm-json", path)
        self.assertExit(proc, 1)
        self.assertIn("copyleft-pkg@2.0.0", proc.stdout)
        self.assertIn("copyleft-pkg@2.1.0", proc.stdout)

    def test_unknown_license_fails(self):
        path = self.pnpm_json({"Unknown": {"mystery": ["0.0.1"]}, "SEE LICENSE IN LICENSE.md": {"custom": ["1.0.0"]}})
        proc = self.gate("--pnpm-json", path)
        self.assertExit(proc, 1)
        self.assertIn("mystery@0.0.1", proc.stdout)
        self.assertIn("custom@1.0.0", proc.stdout)

    def test_malformed_pnpm_output_fails_closed(self):
        path = write(self.root, "bad.json", '["no", "es", "un", "objeto"]')
        proc = self.gate("--pnpm-json", str(path))
        self.assertExit(proc, 1)
        self.assertIn("formato inesperado", proc.stdout)

    def test_missing_install_fails_closed(self):
        write(self.root, "package.json", '{"name": "root", "private": true}')
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("pnpm install --frozen-lockfile", proc.stdout)

    def test_repository_without_pnpm_workspace_warns_and_passes(self):
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("AVISO", proc.stdout)

    def test_exception_with_trailing_wildcard_covers_platform_variants(self):
        path = self.pnpm_json({"MPL-2.0": {"lightningcss": ["1.33.0"], "lightningcss-linux-x64-gnu": ["1.33.0"],
                                           "lightningcss-darwin-arm64": ["1.33.0"], "other-mpl": ["1.0.0"]}})

        def policy_with(package: str, version: str = "1.33.0"):
            return write(self.root, "policy.json", json.dumps({"allowed": ["MIT"], "exceptions": [
                {"ecosystem": "npm", "package": package, "version": version,
                 "justification": "Herramienta de build (CSS de Vite); no se redistribuye.", "date": "2026-11-14"}]}))

        proc = self.gate("--pnpm-json", path, "--policy", str(policy_with("lightningcss*")))
        self.assertExit(proc, 1)  # other-mpl@1.0.0 no está cubierto
        self.assertIn("other-mpl@1.0.0", proc.stdout)
        self.assertNotIn("lightningcss", proc.stdout.replace("lightningcss*", ""))
        # La versión sigue siendo exacta: otra versión no queda cubierta por el comodín de nombre.
        proc = self.gate("--pnpm-json", path, "--policy", str(policy_with("lightningcss*", "1.32.0")))
        self.assertExit(proc, 1)
        self.assertIn("lightningcss-linux-x64-gnu@1.33.0", proc.stdout)

    def test_wildcard_is_only_accepted_as_a_trailing_family_prefix(self):
        for bad in ("*", "ab*", "a*b", "**", "*pkg"):
            path = write(self.root, "policy.json", json.dumps({"allowed": ["MIT"], "exceptions": [
                {"ecosystem": "npm", "package": bad, "version": "1.0.0", "justification": "x", "date": "2026-11-14"}]}))
            with self.assertRaises(load_tool("check_licenses.py").ToolError, msg=bad):
                load_tool("check_licenses.py").load_policy(path)

    def run_with_fake_pnpm(self, script: str):
        """Ejecuta el gate con un `pnpm` falso en el PATH para probar la integración con el subproceso."""
        import os
        import stat
        import subprocess
        import sys
        from _support import TOOLS_DIR
        bin_dir = self.root / "fake-bin"
        bin_dir.mkdir()
        if script:
            fake = bin_dir / "pnpm"
            fake.write_text("#!/bin/sh\n" + script, encoding="utf-8")
            fake.chmod(fake.stat().st_mode | stat.S_IXUSR)
        write(self.root, "package.json", '{"name": "root", "private": true}')
        (self.root / "node_modules").mkdir()
        env = {**os.environ, "PATH": str(bin_dir), "PYTHONDONTWRITEBYTECODE": "1"}
        return subprocess.run([sys.executable, str(TOOLS_DIR / "check_licenses.py"), "--ecosystem", "npm", "--root", str(self.root)],
                              capture_output=True, text=True, encoding="utf-8", env=env, timeout=60)

    @unittest.skipIf(__import__("os").name == "nt", "usa un script de shell como pnpm falso")
    def test_runs_pnpm_licenses_list_json_in_the_root(self):
        proc = self.run_with_fake_pnpm(
            '[ "$1 $2 $3" = "licenses list --json" ] || { echo "argumentos inesperados: $*" >&2; exit 9; }\n'
            'echo \'{"MIT": [{"name": "left", "versions": ["1.0.0"], "license": "MIT"}]}\'\n')
        self.assertExit(proc, 0)
        self.assertIn("1 paquete(s)", proc.stdout)

    @unittest.skipIf(__import__("os").name == "nt", "usa un script de shell como pnpm falso")
    def test_pnpm_failure_fails_closed_with_install_hint(self):
        proc = self.run_with_fake_pnpm('echo "ERR_PNPM_NO_IMPORTER_MANIFEST_FOUND" >&2\nexit 1\n')
        self.assertExit(proc, 1)
        self.assertIn("pnpm install --frozen-lockfile", proc.stdout)
        self.assertIn("ERR_PNPM_NO_IMPORTER_MANIFEST_FOUND", proc.stdout)

    def test_missing_pnpm_executable_fails_closed(self):
        proc = self.run_with_fake_pnpm("")
        self.assertExit(proc, 1)
        self.assertIn("No se encontró `pnpm`", proc.stdout)

    def test_exception_for_npm_package(self):
        path = self.pnpm_json({"GPL-3.0": {"copyleft-pkg": ["2.0.0"]}})
        policy = write(self.root, "policy.json", json.dumps({"allowed": ["MIT"], "exceptions": [
            {"ecosystem": "npm", "package": "copyleft-pkg", "version": "2.0.0", "justification": "Solo en herramientas de desarrollo.", "date": "2026-11-14"}]}))
        self.assertExit(self.gate("--pnpm-json", path, "--policy", str(policy)), 0)


if __name__ == "__main__":
    unittest.main()
