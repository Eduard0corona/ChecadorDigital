"""Autopruebas de tools/check_banned_packages.py (05 §3.4 regla 4)."""
import json
import unittest

from _support import TempRepoTestCase, load_tool, run_tool, write, write_assets

CLEAN_PROPS = """
<Project>
  <PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>
  <ItemGroup>
    <PackageVersion Include="Microsoft.Extensions.Http.Resilience" Version="10.0.0" />
    <PackageVersion Include="xunit.v3" Version="3.0.0" />
  </ItemGroup>
</Project>
"""

CLEAN_CSPROJ = """
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.Http.Resilience" />
  </ItemGroup>
</Project>
"""


class BannedRuleTests(unittest.TestCase):
    def setUp(self) -> None:
        self.tool = load_tool("check_banned_packages.py")

    def matching(self, name: str, direct: bool = True) -> list[str]:
        return [r.label for r in self.tool.BANNED_RULES if r.matches(name) and (direct or not r.direct_only)]

    def test_exact_and_wildcard_names_are_case_insensitive(self):
        self.assertEqual(self.matching("MediatR"), ["MediatR"])
        self.assertEqual(self.matching("mediatr"), ["MediatR"])
        self.assertEqual(self.matching("MassTransit"), ["MassTransit"])
        self.assertEqual(self.matching("MASSTRANSIT.RabbitMQ"), ["MassTransit"])
        self.assertEqual(self.matching("AutoMapper.Extensions.Microsoft.DependencyInjection"), ["AutoMapper"])
        self.assertEqual(self.matching("FluentAssertions.Analyzers"), ["FluentAssertions"])

    def test_similar_names_are_not_banned(self):
        for name in ("MediatRX", "MassTransitFoo", "AutoMapperish", "Shouldly", "Microsoft.Extensions.Http.Resilience"):
            self.assertEqual(self.matching(name), [], msg=name)

    def test_polly_is_direct_only(self):
        self.assertEqual(self.matching("Polly", direct=True), ["Polly"])
        self.assertEqual(self.matching("Polly.Core", direct=True), ["Polly"])
        self.assertEqual(self.matching("Microsoft.Extensions.Http.Polly", direct=True), ["Polly"])
        self.assertEqual(self.matching("Polly", direct=False), [])


class BannedPackagesCliTests(TempRepoTestCase):
    def run_gate(self):
        return run_tool("check_banned_packages.py", "--root", str(self.root))

    def test_clean_repository_passes(self):
        write(self.root, "Directory.Packages.props", CLEAN_PROPS)
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        proc = self.run_gate()
        self.assertExit(proc, 0)
        self.assertIn("OK", proc.stdout)

    def test_empty_repository_passes(self):
        self.assertExit(self.run_gate(), 0)

    def test_script_is_executable_with_python3_shebang(self):
        from _support import TOOLS_DIR
        path = TOOLS_DIR / "check_banned_packages.py"
        self.assertTrue(path.read_text(encoding="utf-8").startswith("#!/usr/bin/env python3"))
        self.assertTrue(path.stat().st_mode & 0o111, "debe ser ejecutable")

    def test_mediatr_in_directory_packages_props_fails(self):
        """Criterio de terminado del plan: un PR que agrega MediatR falla en CI."""
        write(self.root, "Directory.Packages.props", CLEAN_PROPS)
        self.assertExit(self.run_gate(), 0)
        write(self.root, "Directory.Packages.props", CLEAN_PROPS.replace(
            "</ItemGroup>", '  <PackageVersion Include="MediatR" Version="12.4.1" />\n  </ItemGroup>'))
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("Directory.Packages.props:6", proc.stdout)
        self.assertIn("'MediatR'", proc.stdout)
        self.assertIn("05 §3.4 regla 4", proc.stdout)

    def test_mediatr_in_csproj_fails_even_in_lowercase_and_single_quotes(self):
        write(self.root, "src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference
                    Include='mediatr'
                    Version="12.0.0" />
              </ItemGroup>
            </Project>
        """)
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("src/App/App.csproj:4", proc.stdout)
        self.assertIn("'mediatr'", proc.stdout)

    def test_each_banned_family_is_reported(self):
        write(self.root, "src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk"><ItemGroup>
              <PackageReference Include="MassTransit.RabbitMQ" Version="8.0.0" />
              <PackageReference Include="AutoMapper" Version="13.0.0" />
              <PackageReference Include="FluentAssertions" Version="8.0.0" />
            </ItemGroup></Project>
        """)
        proc = self.run_gate()
        self.assertExit(proc, 1)
        for name in ("MassTransit.RabbitMQ", "AutoMapper", "FluentAssertions"):
            self.assertIn(f"'{name}'", proc.stdout)

    def test_semicolon_lists_and_update_attribute(self):
        write(self.root, "Directory.Build.targets", """
            <Project><ItemGroup>
              <PackageReference Include="Shouldly;MediatR" />
              <PackageReference Update="AutoMapper" Version="13.0.0" />
            </ItemGroup></Project>
        """)
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("'MediatR'", proc.stdout)
        self.assertIn("'AutoMapper'", proc.stdout)

    def test_commented_out_reference_is_ignored(self):
        write(self.root, "src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk"><ItemGroup>
              <!-- <PackageReference Include="MediatR" Version="12.0.0" /> -->
            </ItemGroup></Project>
        """)
        self.assertExit(self.run_gate(), 0)

    def test_remove_item_is_not_a_reference(self):
        write(self.root, "src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk"><ItemGroup>
              <PackageReference Remove="MediatR" />
            </ItemGroup></Project>
        """)
        self.assertExit(self.run_gate(), 0)

    def test_polly_direct_reference_fails(self):
        write(self.root, "src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk"><ItemGroup>
              <PackageReference Include="Polly.Core" Version="8.4.2" />
            </ItemGroup></Project>
        """)
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("'Polly.Core'", proc.stdout)

    def test_polly_transitive_through_resilience_passes(self):
        """Polly.* llega por Microsoft.Extensions.Http.Resilience: permitido (05 §3.4 regla 4)."""
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        write_assets(
            self.root / "src/App", self.root / "cache",
            {"Microsoft.Extensions.Http.Resilience/10.0.0": None, "Polly.Core/8.4.2": None, "Polly.Extensions/8.4.2": None},
            direct=["Microsoft.Extensions.Http.Resilience"],
            dependencies={"Microsoft.Extensions.Http.Resilience/10.0.0": ["Polly.Core", "Polly.Extensions"]},
        )
        proc = self.run_gate()
        self.assertExit(proc, 0)

    def test_polly_direct_in_assets_fails(self):
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        write_assets(self.root / "src/App", self.root / "cache", {"Polly/8.4.2": None}, direct=["Polly"])
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("project.assets.json", proc.stdout)
        self.assertIn("'Polly'", proc.stdout)

    def test_mediatr_transitive_in_assets_fails_and_names_the_parent(self):
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        write_assets(
            self.root / "src/App", self.root / "cache",
            {"Some.Library/1.0.0": None, "MediatR/12.4.1": None}, direct=["Some.Library"],
            dependencies={"Some.Library/1.0.0": ["MediatR"]},
        )
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("transitivo", proc.stdout)
        self.assertIn("Some.Library 1.0.0", proc.stdout)

    def run_gate_with(self, *extra: str):
        return run_tool("check_banned_packages.py", "--root", str(self.root), *extra)

    def test_polly_via_another_package_fails(self):
        """Polly que llega por un paquete ajeno a Http.Resilience incumple 05 §3.4 regla 4 (no solo "es transitivo")."""
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        write_assets(
            self.root / "src/App", self.root / "cache",
            {"Acme.HttpClient/1.0.0": None, "Polly/8.6.0": None}, direct=["Acme.HttpClient"],
            dependencies={"Acme.HttpClient/1.0.0": ["Polly"]},
        )
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("acme.httpclient", proc.stdout.lower())
        self.assertIn("Microsoft.Extensions.Http.Resilience", proc.stdout)

    def test_polly_via_a_lookalike_package_fails(self):
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        write_assets(
            self.root / "src/App", self.root / "cache",
            {"Microsoft.Extensions.Http.Resilience.Extras/1.0.0": None, "Polly.Core/8.4.2": None},
            direct=["Microsoft.Extensions.Http.Resilience.Extras"],
            dependencies={"Microsoft.Extensions.Http.Resilience.Extras/1.0.0": ["Polly.Core"]},
        )
        self.assertExit(self.run_gate(), 1)

    def test_direct_microsoft_extensions_resilience_fails(self):
        """Resilience referenciado directo ya no es la vía permitida: el único punto de entrada es Http.Resilience."""
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        write_assets(
            self.root / "src/App", self.root / "cache",
            {"Microsoft.Extensions.Resilience/10.0.0": None, "Polly.Core/8.4.2": None},
            direct=["Microsoft.Extensions.Resilience"],
            dependencies={"Microsoft.Extensions.Resilience/10.0.0": ["Polly.Core"]},
        )
        self.assertExit(self.run_gate(), 1)

    def test_resilience_reached_through_another_package_fails(self):
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        write_assets(
            self.root / "src/App", self.root / "cache",
            {"Acme.Lib/1.0.0": None, "Microsoft.Extensions.Resilience/10.0.0": None, "Polly.Core/8.4.2": None},
            direct=["Acme.Lib"],
            dependencies={"Acme.Lib/1.0.0": ["Microsoft.Extensions.Resilience"],
                          "Microsoft.Extensions.Resilience/10.0.0": ["Polly.Core"]},
        )
        self.assertExit(self.run_gate(), 1)

    def test_polly_via_another_package_in_a_second_target_framework_fails(self):
        """Multi-target: el grafo de net9.0 también cuenta, aunque net10.0 no traiga Polly."""
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        write_assets(
            self.root / "src/App", self.root / "cache",
            {"Acme.Http/1.0.0": None, "Polly/8.6.0": None}, direct=["Acme.Http"],
            dependencies={}, extra_tfm_dependencies={"Acme.Http/1.0.0": ["Polly"]},
        )
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("acme.http", proc.stdout.lower())

    def test_polly_through_http_resilience_and_resilience_passes(self):
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        write_assets(
            self.root / "src/App", self.root / "cache",
            {"Microsoft.Extensions.Http.Resilience/10.0.0": None, "Microsoft.Extensions.Resilience/10.0.0": None,
             "Polly.Core/8.4.2": None},
            direct=["Microsoft.Extensions.Http.Resilience"],
            dependencies={"Microsoft.Extensions.Http.Resilience/10.0.0": ["Microsoft.Extensions.Resilience"],
                          "Microsoft.Extensions.Resilience/10.0.0": ["Polly.Core"]},
        )
        self.assertExit(self.run_gate_with("--require-assets"), 0)

    def test_require_assets_without_restore_fails_closed(self):
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        self.assertExit(self.run_gate(), 0)  # sin --require-assets (job de CI Guards, sin restore) pasa
        proc = self.run_gate_with("--require-assets")
        self.assertExit(proc, 1)
        self.assertIn("dotnet restore", proc.stdout)

    def test_require_assets_needs_one_file_per_project(self):
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        write(self.root, "src/Lib/Lib.csproj", CLEAN_CSPROJ)
        write_assets(self.root / "src/App", self.root / "cache", {"Shouldly/4.3.0": None}, direct=["Shouldly"])
        proc = self.run_gate_with("--require-assets")
        self.assertExit(proc, 1)
        self.assertIn("src/Lib/Lib.csproj", proc.stdout)

    def test_artifacts_output_layout_is_scanned(self):
        """Con UseArtifactsOutput el archivo queda en artifacts/obj/<Proyecto>/: se revisa y cubre al proyecto."""
        write(self.root, "src/App/App.csproj", CLEAN_CSPROJ)
        assets_dir = self.root / "artifacts/obj/App"
        write_assets(
            self.root / "src/App", self.root / "cache",
            {"Some.Library/1.0.0": None, "MediatR/12.4.1": None}, direct=["Some.Library"],
            dependencies={"Some.Library/1.0.0": ["MediatR"]},
            assets_dir=assets_dir, project_path=self.root / "src/App/App.csproj",
        )
        proc = self.run_gate_with("--require-assets")
        self.assertExit(proc, 1)
        self.assertIn("MediatR", proc.stdout)
        self.assertNotIn("no hay project.assets.json", proc.stdout)

    def test_packages_lock_json_direct_vs_transitive_polly(self):
        write(self.root, "src/App/packages.lock.json", json.dumps({
            "version": 2,
            "dependencies": {"net10.0": {
                "Microsoft.Extensions.Http.Resilience": {"type": "Direct", "requested": "[10.0.0, )", "resolved": "10.0.0"},
                "Polly.Core": {"type": "Transitive", "resolved": "8.4.2"},
            }},
        }, indent=2))
        self.assertExit(self.run_gate(), 0)
        write(self.root, "src/App/packages.lock.json", json.dumps({
            "version": 2,
            "dependencies": {"net10.0": {
                "Polly.Core": {"type": "Direct", "requested": "[8.4.2, )", "resolved": "8.4.2"},
                "MediatR": {"type": "Transitive", "resolved": "12.4.1"},
            }},
        }, indent=2))
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("'Polly.Core'", proc.stdout)
        self.assertIn("'MediatR'", proc.stdout)

    def test_dotnet_tools_manifest(self):
        write(self.root, ".config/dotnet-tools.json", json.dumps({
            "version": 1, "isRoot": True,
            "tools": {"dotnet-ef": {"version": "10.0.0", "commands": ["dotnet-ef"]}},
        }, indent=2))
        self.assertExit(self.run_gate(), 0)
        write(self.root, ".config/dotnet-tools.json", json.dumps({
            "version": 1, "isRoot": True,
            "tools": {"automapper.tool": {"version": "1.0.0", "commands": ["x"]}},
        }, indent=2))
        self.assertExit(self.run_gate(), 1)

    def test_polly_package_version_only_warns(self):
        write(self.root, "Directory.Packages.props", CLEAN_PROPS.replace(
            "</ItemGroup>", '  <PackageVersion Include="Polly.Core" Version="8.4.2" />\n  </ItemGroup>'))
        proc = self.run_gate()
        self.assertExit(proc, 0)
        self.assertIn("AVISO", proc.stdout)
        self.assertIn("Polly.Core", proc.stdout)

    def test_ignored_directories(self):
        """Las carpetas generadas o de terceros se ignoran en el recorrido, pero docs/ ya no es un punto ciego."""
        banned = '<Project><ItemGroup><PackageReference Include="MediatR" Version="1" /></ItemGroup></Project>'
        write(self.root, "node_modules/x/x.csproj", banned)
        write(self.root, "src/App/bin/Debug/x.csproj", banned)
        write(self.root, "src/App/obj/x.csproj", banned)
        self.assertExit(self.run_gate(), 0)
        write(self.root, "docs/other/x.csproj", banned)
        self.assertExit(self.run_gate(), 1)

    def test_docs_normative_is_not_a_blind_spot(self):
        """Regresión de la revisión de seguridad: un .csproj bajo docs/normative se compila si está en la solución."""
        banned = '<Project><ItemGroup><PackageReference Include="MediatR" Version="1" /></ItemGroup></Project>'
        write(self.root, "docs/normative/v0.4/ejemplo.csproj", banned)
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("docs/normative/v0.4/ejemplo.csproj:1", proc.stdout)

    def test_project_in_ignored_folder_is_scanned_when_the_solution_lists_it(self):
        """Regresión: Jornada.slnx puede listar un proyecto dentro de node_modules; se revisa aunque el recorrido lo pode."""
        banned = '<Project><ItemGroup><PackageReference Include="MassTransit" Version="8.2.5" /></ItemGroup></Project>'
        write(self.root, "src/node_modules/Evil2/Evil2.csproj", banned)
        self.assertExit(self.run_gate(), 0)  # sin solución que lo liste, es contenido de terceros
        write(self.root, "Jornada.slnx", '<Solution><Project Path="src/node_modules/Evil2/Evil2.csproj" /></Solution>')
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("src/node_modules/Evil2/Evil2.csproj:1", proc.stdout)

    def test_project_reference_closure_is_scanned(self):
        banned = '<Project><ItemGroup><PackageReference Include="AutoMapper" Version="14.0.0" /></ItemGroup></Project>'
        write(self.root, "src/App/App.csproj",
              '<Project><ItemGroup><ProjectReference Include="..\\..\\libs\\bin\\Hidden\\Hidden.csproj" /></ItemGroup></Project>')
        write(self.root, "libs/bin/Hidden/Hidden.csproj", banned)
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("libs/bin/Hidden/Hidden.csproj:1", proc.stdout)

    def test_solution_listing_a_missing_project_fails_closed(self):
        write(self.root, "Jornada.slnx", '<Solution><Project Path="src/Falta/Falta.csproj" /></Solution>')
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("no existe", proc.stdout)

    def test_directory_build_props_above_a_project_in_an_ignored_folder_is_scanned(self):
        write(self.root, "src/node_modules/Evil/Directory.Build.props",
              '<Project><ItemGroup><GlobalPackageReference Include="MediatR" Version="12.4.1" /></ItemGroup></Project>')
        write(self.root, "src/node_modules/Evil/Evil.csproj", CLEAN_CSPROJ)
        write(self.root, "Jornada.slnx", '<Solution><Project Path="src/node_modules/Evil/Evil.csproj" /></Solution>')
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("src/node_modules/Evil/Directory.Build.props:1", proc.stdout)

    def test_item_and_attribute_names_are_case_insensitive(self):
        """MSBuild no distingue mayúsculas en los nombres de ítem ni de atributo (<packagereference include=...>)."""
        write(self.root, "src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <packagereference include="MediatR" VersionOverride="12.4.1" />
                <PACKAGEREFERENCE INCLUDE="MassTransit" />
              </ItemGroup>
            </Project>
        """)
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("'MediatR'", proc.stdout)
        self.assertIn("'MassTransit'", proc.stdout)

    def test_unresolved_msbuild_property_in_a_package_item_fails_closed(self):
        write(self.root, "src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><Evil>AutoMapper</Evil></PropertyGroup>
              <ItemGroup><PackageReference Include="$(Evil)" VersionOverride="14.0.0" /></ItemGroup>
            </Project>
        """)
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("NO VERIFICABLE", proc.stdout)
        self.assertIn("src/App/App.csproj:3", proc.stdout)

    def test_property_in_an_assembly_reference_is_ignored(self):
        write(self.root, "src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup><Reference Include="$(MSBuildToolsPath)\\Microsoft.Build.dll" /></ItemGroup>
            </Project>
        """)
        self.assertExit(self.run_gate(), 0)

    def test_file_based_app_directive(self):
        write(self.root, "scripts/Run.cs", "#:package MediatR@12.4.1\nConsole.WriteLine(1);\n")
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("#:package", proc.stdout)

    def test_packages_config(self):
        write(self.root, "legacy/packages.config", '<packages><package id="FluentAssertions" version="6.0.0" /></packages>')
        proc = self.run_gate()
        self.assertExit(proc, 1)
        self.assertIn("legacy/packages.config:1", proc.stdout)

    def test_invalid_root_fails_with_message(self):
        proc = run_tool("check_banned_packages.py", "--root", str(self.root / "no-existe"))
        self.assertExit(proc, 1)
        self.assertIn("ERROR", proc.stdout)

    def test_banned_symbols_file_does_not_trigger(self):
        """BannedSymbols.txt nombra los espacios de nombres prohibidos y no es una referencia."""
        write(self.root, "BannedSymbols.txt", "N:MediatR\nN:MassTransit\n")
        self.assertExit(self.run_gate(), 0)


if __name__ == "__main__":
    unittest.main()
