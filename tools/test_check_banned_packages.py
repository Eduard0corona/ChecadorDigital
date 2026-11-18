"""Pruebas de tools/check_banned_packages.py: python3 -I -m unittest discover -s tools -p 'test_*.py'"""
import json
import pathlib
import sys
import tempfile
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import check_banned_packages as cbp  # noqa: E402


def write(root, relative, text):
    path = root / relative
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")


class SourceTests(unittest.TestCase):
    def run_sources(self, files):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            for name, text in files.items():
                write(root, name, text)
            return list(cbp.source_problems(root))

    def test_mediatr_in_csproj_fails(self):
        found = self.run_sources({"src/A/A.csproj": '<Project><ItemGroup><PackageReference Include="MediatR" /></ItemGroup></Project>'})
        self.assertEqual(len(found), 1)

    def test_central_package_version_fails(self):
        found = self.run_sources({"Directory.Packages.props": '<Project><ItemGroup><PackageVersion Include="FluentAssertions" Version="8.0.0" /></ItemGroup></Project>'})
        self.assertEqual(len(found), 1)

    def test_prefixed_and_direct_polly_fail(self):
        found = self.run_sources({"A.csproj": '<PackageReference Include="MassTransit.Azure.ServiceBus.Core" />\n<PackageReference Include="Polly.Core" />'})
        self.assertEqual(len(found), 2)

    def test_allowed_packages_pass(self):
        found = self.run_sources({"A.csproj": '<PackageReference Include="Microsoft.Extensions.Http.Resilience" />\n<PackageReference Include="Shouldly" />\n<PackageReference Include="NodaTime" />'})
        self.assertEqual(found, [])

    def test_tag_split_across_lines_fails(self):
        found = self.run_sources({"A.csproj": "<Project><ItemGroup>\n<PackageReference\n  Include=\"Polly\"\n  Version=\"8.0.0\" />\n</ItemGroup></Project>"})
        self.assertEqual(len(found), 1)

    def test_single_quotes_fail(self):
        found = self.run_sources({"A.csproj": "<Project><ItemGroup><PackageReference Include='Polly' /></ItemGroup></Project>"})
        self.assertEqual(len(found), 1)

    def test_attribute_order_and_update_fail(self):
        found = self.run_sources({"A.csproj": '<Project><ItemGroup><PackageReference Version="1.0" Update="AutoMapper" /></ItemGroup></Project>'})
        self.assertEqual(len(found), 1)

    def test_packages_config_fails(self):
        found = self.run_sources({"packages.config": '<?xml version="1.0"?><packages><package id="MediatR" version="12.0.0" /></packages>'})
        self.assertEqual(len(found), 1)

    def test_invalid_xml_falls_back_to_text_search(self):
        found = self.run_sources({"A.props": "<Project><ItemGroup><PackageVersion\n Include='FluentAssertions' Version='8' />"})
        self.assertEqual(len(found), 1)

    def test_semicolon_list_is_checked_part_by_part(self):
        found = self.run_sources({"A.csproj": '<Project><ItemGroup><PackageReference Include="NodaTime;MediatR" /></ItemGroup></Project>'})
        self.assertEqual(len(found), 1)

    def test_semicolon_list_in_text_fallback(self):
        found = self.run_sources({"A.props": "<Project><ItemGroup><PackageVersion Include='NodaTime;AutoMapper' />"})
        self.assertEqual(len(found), 1)

    def test_name_that_only_contains_a_banned_one_passes(self):
        found = self.run_sources({"A.csproj": '<PackageReference Include="MyMediatRThing" />'})
        self.assertEqual(found, [])


def assets(libraries, targets=None, direct=None):
    return json.dumps({
        "libraries": {k: {} for k in libraries},
        "targets": {"net10.0": targets or {}},
        "projectFileDependencyGroups": {"net10.0": direct or []},
    })


class AssetTests(unittest.TestCase):
    def run_assets(self, text, relative="src/A/obj/project.assets.json"):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            write(root, relative, text)
            return list(cbp.asset_problems(root))

    def test_transitive_banned_package_fails(self):
        self.assertEqual(len(self.run_assets(assets(["AutoMapper/14.0.0", "NodaTime/3.2.0"]))), 1)

    def test_artifacts_output_layout_is_scanned(self):
        found = self.run_assets(assets(["AutoMapper/14.0.0"]), "artifacts/obj/A/project.assets.json")
        self.assertEqual(len(found), 1)

    REAL_CHAIN = {
        "Microsoft.Extensions.Http.Resilience/10.0.0": {"dependencies": {"Microsoft.Extensions.Resilience": "10.0.0"}},
        "Microsoft.Extensions.Resilience/10.0.0": {"dependencies": {"Polly.Extensions": "8.6.0", "Polly.Core": "8.6.0"}},
        "Polly.Extensions/8.6.0": {"dependencies": {"Polly.Core": "8.6.0"}},
    }
    LIBRARIES = ["Microsoft.Extensions.Http.Resilience/10.0.0", "Microsoft.Extensions.Resilience/10.0.0",
                 "Polly.Extensions/8.6.0", "Polly.Core/8.6.0"]

    def test_polly_via_the_real_http_resilience_chain_is_allowed(self):
        text = assets(self.LIBRARIES, targets=self.REAL_CHAIN,
                      direct=["Microsoft.Extensions.Http.Resilience >= 10.0.0"])
        self.assertEqual(self.run_assets(text), [])

    def test_direct_microsoft_extensions_resilience_fails(self):
        text = assets(self.LIBRARIES[1:], targets={k: v for k, v in self.REAL_CHAIN.items() if not k.startswith("Microsoft.Extensions.Http")},
                      direct=["Microsoft.Extensions.Resilience >= 10.0.0"])
        self.assertGreaterEqual(len(self.run_assets(text)), 1)

    def test_resilience_reached_through_another_package_fails(self):
        chain = dict(self.REAL_CHAIN)
        chain["Acme.Http/1.0.0"] = {"dependencies": {"Microsoft.Extensions.Resilience": "10.0.0"}}
        del chain["Microsoft.Extensions.Http.Resilience/10.0.0"]
        text = assets(self.LIBRARIES[1:] + ["Acme.Http/1.0.0"], targets=chain, direct=["Acme.Http >= 1.0.0"])
        self.assertGreaterEqual(len(self.run_assets(text)), 1)

    def test_polly_via_another_package_fails(self):
        text = assets(["Polly/8.6.0", "Acme.HttpClient/1.0.0"],
                      targets={"Acme.HttpClient/1.0.0": {"dependencies": {"Polly": "8.6.0"}}})
        self.assertEqual(len(self.run_assets(text)), 1)

    def test_polly_via_a_lookalike_package_fails(self):
        text = assets(["Polly/8.6.0", "PollyEx/1.0.0", "Acme.Http/1.0.0"],
                      targets={"Acme.Http/1.0.0": {"dependencies": {"PollyEx": "1.0.0"}},
                               "PollyEx/1.0.0": {"dependencies": {"Polly": "8.6.0"}}})
        self.assertEqual(len(self.run_assets(text)), 1)

    def test_direct_polly_fails(self):
        self.assertEqual(len(self.run_assets(assets(["Polly.Core/8.6.0"], direct=["Polly.Core >= 8.6.0"]))), 1)


class MainTests(unittest.TestCase):
    def test_assets_mode_without_any_assets_file_fails(self):
        with tempfile.TemporaryDirectory() as tmp:
            self.assertEqual(cbp.main(["--assets", tmp]), 1)

    def test_sources_mode_without_projects_passes(self):
        with tempfile.TemporaryDirectory() as tmp:
            self.assertEqual(cbp.main([tmp]), 0)


if __name__ == "__main__":
    unittest.main()
