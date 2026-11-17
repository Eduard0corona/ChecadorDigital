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

    def test_name_that_only_contains_a_banned_one_passes(self):
        found = self.run_sources({"A.csproj": '<PackageReference Include="MyMediatRThing" />'})
        self.assertEqual(found, [])


class AssetTests(unittest.TestCase):
    def run_assets(self, libraries):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            write(root, "src/A/obj/project.assets.json", json.dumps({"libraries": {k: {} for k in libraries}}))
            return list(cbp.asset_problems(root))

    def test_transitive_banned_package_fails(self):
        self.assertEqual(len(self.run_assets(["AutoMapper/14.0.0", "NodaTime/3.2.0"])), 1)

    def test_transitive_polly_is_allowed(self):
        self.assertEqual(self.run_assets(["Polly.Core/8.6.0", "Polly.Extensions/8.6.0"]), [])


if __name__ == "__main__":
    unittest.main()
