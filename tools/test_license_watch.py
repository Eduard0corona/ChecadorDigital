import io
import json
import pathlib
import re
import sys
import tempfile
import unittest
import zipfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import license_watch as lw  # noqa: E402


class FakeRegistry:
    """data[(eco, name)] = {"latest": "2.0.0", "licenses": {"1.0.0": "MIT", "2.0.0": "BUSL-1.1"}}"""

    def __init__(self, data, down=False):
        self.data, self.down = data, down

    def latest(self, eco, name):
        if self.down:
            raise OSError("sin red")
        return self.data[(eco, name)]["latest"]

    def license_of(self, eco, name, version):
        if self.down:
            raise OSError("sin red")
        return self.data[(eco, name)]["licenses"][version]


def dep(name, version="1.0.0", eco="nuget"):
    return {"ecosystem": eco, "name": name, "version": version}


class ClassifyTests(unittest.TestCase):
    def test_lista_de_05_3_4_1(self):
        for expr in ("MIT", "Apache-2.0", "BSD-3-Clause", "0BSD", "CC0-1.0", "mit"):
            self.assertEqual(lw.classify(expr), "permitted", expr)
        for expr in ("MPL-2.0", "LGPL-3.0-only", "ODbL-1.0", "OFL-1.1", "CC-BY-4.0"):
            self.assertEqual(lw.classify(expr), "conditioned", expr)
        for expr in ("AGPL-3.0-only", "GPL-2.0-or-later", "GPL-3.0+", "SSPL-1.0", "BUSL-1.1", "Elastic-2.0", "CC-BY-NC-4.0",
                     "PolyForm-Noncommercial-1.0.0", "GPL-2.0 WITH Classpath-exception-2.0"):
            self.assertEqual(lw.classify(expr), "prohibited", expr)

    def test_excepcion_with_solo_se_acepta_si_es_de_la_lista_cerrada(self):
        self.assertEqual(lw.classify("Apache-2.0 WITH LLVM-exception"), "permitted")
        self.assertEqual(lw.classify("apache-2.0 with llvm-EXCEPTION"), "permitted")
        self.assertEqual(lw.classify("MPL-2.0 WITH Classpath-exception-2.0"), "conditioned")
        self.assertEqual(lw.classify("Apache-2.0 WITH Commons-Clause"), "unlisted")
        self.assertEqual(lw.classify("MIT WITH LicenseRef-NoCommercial"), "unlisted")
        self.assertEqual(lw.classify("MPL-2.0 WITH Commons-Clause"), "unlisted")
        # Una excepción desconocida nunca mejora una licencia prohibida.
        self.assertEqual(lw.classify("GPL-2.0-only WITH Classpath-exception-2.0"), "prohibited")
        self.assertEqual(lw.classify("GPL-2.0-only WITH Commons-Clause"), "prohibited")
        # OR elige la mejor opción: una opción limpia sigue ganando.
        self.assertEqual(lw.classify("MIT OR Apache-2.0 WITH Commons-Clause"), "permitted")

    def test_licencia_con_excepcion_desconocida_se_marca_aunque_no_haya_version_en_uso(self):
        reg = FakeRegistry({("npm", "x"): {"latest": "2.0.0", "licenses": {"2.0.0": "Apache-2.0 WITH Commons-Clause"}}})
        findings, _ = lw.evaluate([dep("x", None, eco="npm")], reg)
        self.assertEqual([f["kind"] for f in findings], ["unlisted"])

    def test_lgpl_no_es_gpl(self):
        self.assertEqual(lw.classify("LGPL-2.1"), "unlisted")

    def test_no_listada_y_vacia(self):
        self.assertEqual(lw.classify("Proprietary"), "unlisted")
        self.assertEqual(lw.classify("SEE LICENSE IN LICENSE.md"), "unlisted")
        self.assertEqual(lw.classify(""), "unknown")
        self.assertEqual(lw.classify(None), "unknown")

    def test_or_elige_la_mejor_y_and_la_peor(self):
        self.assertEqual(lw.classify("MIT OR GPL-3.0-only"), "permitted")
        self.assertEqual(lw.classify("MIT AND GPL-3.0-only"), "prohibited")
        self.assertEqual(lw.classify("(MIT OR Apache-2.0)"), "permitted")
        self.assertEqual(lw.classify("Apache-2.0 WITH LLVM-exception"), "permitted")

    def test_precedencia_mixta_con_parentesis_se_pide_revision(self):
        self.assertEqual(lw.classify("(MIT AND ISC) OR GPL-3.0-only"), "unknown")


class RegistryParsingTests(unittest.TestCase):
    def test_nuspec_expression(self):
        xml = '<package xmlns="x"><metadata><license type="expression">MIT</license></metadata></package>'
        self.assertEqual(lw.nuspec_license(xml), "MIT")

    def test_nuspec_license_url_de_nuget(self):
        xml = '<package><metadata><licenseUrl>https://licenses.nuget.org/Apache-2.0</licenseUrl></metadata></package>'
        self.assertEqual(lw.nuspec_license(xml), "Apache-2.0")

    def test_nuspec_url_cualquiera_es_desconocida(self):
        xml = '<package><metadata><licenseUrl>https://example.com/license.txt</licenseUrl></metadata></package>'
        self.assertEqual(lw.classify(lw.nuspec_license(xml)), "unlisted")

    def test_nuspec_archivo_y_sin_licencia(self):
        self.assertTrue(lw.nuspec_license('<package><metadata><license type="file">LICENSE.txt</license></metadata></package>').startswith("file:"))
        self.assertEqual(lw.nuspec_license("<package><metadata/></package>"), "")

    def test_npm_formas_de_licencia(self):
        self.assertEqual(lw.npm_license({"license": "MIT"}), "MIT")
        self.assertEqual(lw.npm_license({"license": {"type": "ISC"}}), "ISC")
        self.assertEqual(lw.npm_license({"licenses": [{"type": "MIT"}, {"type": "Apache-2.0"}]}), "MIT OR Apache-2.0")
        self.assertEqual(lw.npm_license({}), "")

    def test_ultima_estable(self):
        self.assertEqual(lw.latest_stable(["1.2.0", "1.10.0", "2.0.0-beta.1", "1.9.9"]), "1.10.0")
        with self.assertRaises(LookupError):
            lw.latest_stable(["1.0.0-rc.1"])


def nupkg(files: dict) -> bytes:
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w") as package:
        for name, text in files.items():
            package.writestr(name, text)
    return buffer.getvalue()


class LicenseFileTests(unittest.TestCase):
    NUSPEC = b'<package><metadata><license type="file">LICENSE.md</license></metadata></package>'

    def registry_with(self, files):
        original = lw._get

        def fake(url, limit=None):
            return self.NUSPEC if url.endswith(".nuspec") else nupkg(files)
        lw._get = fake
        self.addCleanup(setattr, lw, "_get", original)
        return lw.Registry()

    def test_la_licencia_de_archivo_incluye_la_huella_del_contenido(self):
        result = self.registry_with({"LICENSE.md": "Gratis hasta US$ 1 M"}).license_of("nuget", "P", "1.0.0")
        self.assertTrue(result.startswith("file:LICENSE.md#sha256:"))
        self.assertEqual(len(result.split("#sha256:")[1]), 16)

    def test_la_huella_cambia_si_cambian_los_terminos_dentro_del_mismo_nombre(self):
        before = self.registry_with({"LICENSE.md": "Gratis hasta US$ 1 M"}).license_of("nuget", "P", "1.0.0")
        after = self.registry_with({"LICENSE.md": "Gratis hasta US$ 100 K"}).license_of("nuget", "P", "2.0.0")
        self.assertNotEqual(before, after)
        reg = FakeRegistry({("nuget", "P"): {"latest": "2.0.0", "licenses": {"1.0.0": before, "2.0.0": after}}})
        findings, _ = lw.evaluate([dep("P")], reg)
        self.assertEqual([f["kind"] for f in findings], ["changed"])
        self.assertIn("sha256", findings[0]["key"])  # el issue cerrado de otros términos no silencia este

    def test_fin_de_linea_y_espacios_finales_no_cambian_la_huella(self):
        a = self.registry_with({"LICENSE.md": "uno\ndos\n"}).license_of("nuget", "P", "1.0.0")
        b = self.registry_with({"LICENSE.md": "uno  \r\ndos\r\n\r\n"}).license_of("nuget", "P", "1.0.0")
        self.assertEqual(a, b)

    def test_busca_el_archivo_sin_importar_mayusculas_ni_separadores(self):
        a = self.registry_with({"LICENSE.md": "x"}).license_of("nuget", "P", "1.0.0")
        b = self.registry_with({"license.MD": "x"}).license_of("nuget", "P", "1.0.0")
        self.assertEqual(a, b)

    def test_la_licencia_aceptada_con_huella_solo_silencia_ese_contenido(self):
        accepted_text = self.registry_with({"LICENSE.md": "terminos viejos"}).license_of("nuget", "P", "1.0.0")
        accepted = [{"ecosystem": "nuget", "name": "P", "license": accepted_text}]
        reg = FakeRegistry({("nuget", "P"): {"latest": "1.0.0", "licenses": {"1.0.0": accepted_text}}})
        self.assertEqual(lw.evaluate([dep("P", None)], reg, accepted), ([], []))
        changed = self.registry_with({"LICENSE.md": "terminos nuevos"}).license_of("nuget", "P", "2.0.0")
        reg = FakeRegistry({("nuget", "P"): {"latest": "2.0.0", "licenses": {"2.0.0": changed}}})
        findings, _ = lw.evaluate([dep("P", None)], reg, accepted)
        self.assertEqual(len(findings), 1)

    def test_archivo_ausente_o_paquete_ilegible_es_respuesta_invalida(self):
        with self.assertRaises(ValueError):
            self.registry_with({"OTRO.txt": "x"}).license_of("nuget", "P", "1.0.0")
        with self.assertRaises(ValueError):
            lw.license_file_digest(b"no es un zip", "LICENSE.md")

    def test_descarga_con_limite_de_tamano(self):
        seen = []
        original = lw._get

        def fake(url, limit=None):
            seen.append(limit)
            return self.NUSPEC if url.endswith(".nuspec") else nupkg({"LICENSE.md": "x"})
        lw._get = fake
        try:
            lw.Registry().license_of("nuget", "P", "1.0.0")
        finally:
            lw._get = original
        self.assertEqual(seen, [None, lw.MAX_PACKAGE_BYTES])


class NugetVersionTests(unittest.TestCase):
    def test_normaliza_como_el_flatcontainer(self):
        for raw, expected in (("13.0", "13.0.0"), ("1.2.3.0", "1.2.3"), ("1.2.3.4", "1.2.3.4"), ("1.2", "1.2.0"), ("4.1.0", "4.1.0"),
                              ("1.02.3", "1.2.3"), ("1.0.0-Beta.1", "1.0.0-beta.1"), ("1.0.0+abc", "1.0.0"), ("7", "7.0.0")):
            self.assertEqual(lw.nuget_version(raw), expected, raw)

    def test_la_url_del_nuspec_usa_la_version_normalizada(self):
        urls = []
        original = lw._get
        lw._get = lambda url: (urls.append(url), b"<package><metadata><license type=\"expression\">MIT</license></metadata></package>")[1]
        try:
            self.assertEqual(lw.Registry().license_of("nuget", "Newtonsoft.Json", "13.0"), "MIT")
        finally:
            lw._get = original
        self.assertEqual(urls, ["https://api.nuget.org/v3-flatcontainer/newtonsoft.json/13.0.0/newtonsoft.json.nuspec"])


class CollectTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = pathlib.Path(self.tmp.name)

    def tearDown(self):
        self.tmp.cleanup()

    def write(self, rel, text):
        path = self.root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def test_nuget_central_y_referencias(self):
        self.write("Directory.Packages.props",
                   '<Project><ItemGroup><PackageVersion Include="Serilog" Version="4.1.0"/>'
                   '<PackageVersion Include="Hangfire.Core" Version="1.8.17"/></ItemGroup></Project>')
        self.write("src/A/A.csproj",
                   '<Project><ItemGroup><PackageReference Include="Serilog"/>'
                   '<PackageReference Include="QuestPDF" Version="2025.7.0"/>'
                   '<PackageReference Include="Algo" Version="$(AlgoVersion)"/></ItemGroup></Project>')
        deps = {d["name"]: d["version"] for d in lw.collect(self.root)}
        self.assertEqual(deps, {"Algo": None, "Hangfire.Core": "1.8.17", "QuestPDF": "2025.7.0", "Serilog": "4.1.0"})

    def test_nuget_con_namespace_y_version_como_elemento(self):
        self.write("a.csproj", '<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003"><ItemGroup>'
                               '<PackageReference Include="X"><Version>3.0.1</Version></PackageReference></ItemGroup></Project>')
        self.assertEqual(lw.collect_nuget(self.root), {"X": "3.0.1"})

    def test_npm_ignora_workspace_y_resuelve_rangos(self):
        self.write("package.json", json.dumps({
            "dependencies": {"react": "^19.1.0", "@jornada/ui": "workspace:*", "x": "github:o/r", "y": "o/r", "z": "file:../z"},
            "devDependencies": {"vite": "~7.0.2", "tipos": "*"}}))
        self.assertEqual(lw.collect_npm(self.root), {"react": "19.1.0", "vite": "7.0.2", "tipos": None})

    def test_alias_de_npm_se_revisa_con_el_paquete_real(self):
        self.write("package.json", json.dumps({"dependencies": {
            "charts": "npm:some-lib@^3.0.0", "ui": "npm:@scope/ui-kit@2.1.0", "sin-version": "npm:otra", "react": "^19.1.0"}}))
        self.assertEqual(lw.collect_npm(self.root),
                         {"some-lib": "3.0.0", "@scope/ui-kit": "2.1.0", "otra": None, "react": "19.1.0"})

    def test_ignora_node_modules_obj_y_docs(self):
        self.write("node_modules/p/package.json", json.dumps({"dependencies": {"a": "1.0.0"}}))
        self.write("obj/b.csproj", '<Project><ItemGroup><PackageReference Include="B" Version="1.0.0"/></ItemGroup></Project>')
        self.write("docs/c.csproj", '<Project><ItemGroup><PackageReference Include="C" Version="1.0.0"/></ItemGroup></Project>')
        self.assertEqual(lw.collect(self.root), [])

    def test_nuget_no_distingue_mayusculas(self):
        self.write("Directory.Packages.props", '<Project><ItemGroup><PackageVersion Include="Serilog" Version="4.1.0"/></ItemGroup></Project>')
        self.write("a.csproj", '<Project><ItemGroup><PackageReference Include="serilog"/><PackageReference Include="SERILOG"/></ItemGroup></Project>')
        self.assertEqual(lw.collect_nuget(self.root), {"Serilog": "4.1.0"})

    def test_sin_dependencias(self):
        self.assertEqual(lw.collect(self.root), [])


class EvaluateTests(unittest.TestCase):
    def test_licencia_que_pasa_a_prohibida_se_marca_como_cambio(self):
        reg = FakeRegistry({("nuget", "X"): {"latest": "2.0.0", "licenses": {"1.0.0": "MIT", "2.0.0": "BUSL-1.1"}}})
        findings, unreachable = lw.evaluate([dep("X")], reg)
        self.assertEqual(unreachable, [])
        self.assertEqual(len(findings), 1)
        f = findings[0]
        self.assertEqual((f["kind"], f["used_license"], f["latest_license"], f["latest_category"]), ("changed", "MIT", "BUSL-1.1", "prohibited"))

    def test_cambio_entre_licencias_permitidas_tambien_se_avisa(self):
        reg = FakeRegistry({("npm", "x"): {"latest": "2.0.0", "licenses": {"1.0.0": "MIT", "2.0.0": "Apache-2.0"}}})
        findings, _ = lw.evaluate([dep("x", eco="npm")], reg)
        self.assertEqual([f["kind"] for f in findings], ["changed"])

    def test_sin_cambio_y_permitida_no_marca(self):
        reg = FakeRegistry({("nuget", "X"): {"latest": "1.5.0", "licenses": {"1.0.0": "MIT", "1.5.0": "MIT"}}})
        self.assertEqual(lw.evaluate([dep("X")], reg), ([], []))

    def test_condicionada_sin_cambio_no_marca(self):
        reg = FakeRegistry({("nuget", "Hangfire.Core"): {"latest": "1.9.0", "licenses": {"1.8.0": "LGPL-3.0-only", "1.9.0": "LGPL-3.0-only"}}})
        self.assertEqual(lw.evaluate([dep("Hangfire.Core", "1.8.0")], reg), ([], []))

    def test_sin_version_en_uso_solo_revisa_la_ultima(self):
        reg = FakeRegistry({("nuget", "X"): {"latest": "2.0.0", "licenses": {"2.0.0": "SSPL-1.0"}}})
        findings, _ = lw.evaluate([dep("X", None)], reg)
        self.assertEqual([f["kind"] for f in findings], ["prohibited"])
        reg = FakeRegistry({("nuget", "X"): {"latest": "2.0.0", "licenses": {"2.0.0": "MIT"}}})
        self.assertEqual(lw.evaluate([dep("X", None)], reg), ([], []))

    def test_no_listada_y_desconocida(self):
        reg = FakeRegistry({("nuget", "A"): {"latest": "1.0.0", "licenses": {"1.0.0": "Proprietary"}},
                            ("nuget", "B"): {"latest": "1.0.0", "licenses": {"1.0.0": ""}}})
        findings, _ = lw.evaluate([dep("A", "1.0.0"), dep("B", "1.0.0")], reg)
        self.assertEqual([f["kind"] for f in findings], ["unlisted", "indeterminate"])

    def test_caida_del_registro_no_es_un_hallazgo(self):
        findings, unreachable = lw.evaluate([dep("X")], FakeRegistry({}, down=True))
        self.assertEqual((findings, [d["name"] for d in unreachable]), ([], ["X"]))

    def test_paquete_inexistente_es_indeterminado_con_clave_propia(self):
        findings, unreachable = lw.evaluate([dep("X")], FakeRegistry({}))
        self.assertEqual(unreachable, [])
        self.assertEqual(findings[0]["kind"], "indeterminate")
        self.assertTrue(findings[0]["key"].endswith(":no-existe"))

    def test_fallo_de_red_al_consultar_la_version_en_uso_se_avisa_y_sigue_con_la_ultima(self):
        class UsedDown(FakeRegistry):
            def license_of(self, eco, name, version):
                if version == "1.0.0":
                    raise OSError("sin red")
                return super().license_of(eco, name, version)
        reg = UsedDown({("nuget", "A"): {"latest": "2.0.0", "licenses": {"2.0.0": "MPL-2.0"}},
                        ("nuget", "B"): {"latest": "2.0.0", "licenses": {"2.0.0": "SSPL-1.0"}}})
        findings, unreachable = lw.evaluate([dep("A"), dep("B")], reg)
        self.assertEqual([d["name"] for d in unreachable], ["A", "B"])
        self.assertEqual([(f["name"], f["kind"]) for f in findings], [("B", "prohibited")])

    def test_version_en_uso_inexistente_es_un_hallazgo_con_clave_propia(self):
        reg = FakeRegistry({("nuget", "X"): {"latest": "2.0.0", "licenses": {"2.0.0": "MIT"}}})
        findings, unreachable = lw.evaluate([dep("X", "13.0.0")], reg)
        self.assertEqual(unreachable, [])
        self.assertEqual([f["kind"] for f in findings], ["indeterminate"])
        self.assertTrue(findings[0]["key"].endswith(":version-en-uso"))

    def test_caida_al_consultar_la_version_en_uso_cuenta_para_el_umbral(self):
        class UsedDown(FakeRegistry):
            def license_of(self, eco, name, version):
                if version == "1.0.0":
                    raise OSError("sin red")
                return super().license_of(eco, name, version)
        reg = UsedDown({("npm", n): {"latest": "2.0.0", "licenses": {"2.0.0": "MIT"}} for n in "abc"})
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            (root / "package.json").write_text(json.dumps({"dependencies": {"a": "1.0.0", "b": "1.0.0", "c": "1.0.0"}}))
            code = lw.main(["scan", "--root", tmp, "--accepted", str(root / "no.json"), "--out", str(root / "f.json")], registry=reg)
            self.assertEqual(code, 1)

    def test_licencia_aceptada_por_el_dueno_no_se_vuelve_a_marcar(self):
        reg = FakeRegistry({("nuget", "QuestPDF"): {"latest": "2026.1.0", "licenses": {"2026.1.0": "file:LICENSE.md"}}})
        accepted = [{"ecosystem": "nuget", "name": "questpdf", "license": "FILE:license.md"}]
        self.assertEqual(lw.evaluate([dep("QuestPDF", None)], reg, accepted), ([], []))
        reg = FakeRegistry({("nuget", "QuestPDF"): {"latest": "2026.1.0", "licenses": {"2026.1.0": "Commercial"}}})
        findings, _ = lw.evaluate([dep("QuestPDF", None)], reg, accepted)
        self.assertEqual(len(findings), 1)

    def test_clave_estable_por_licencia_no_por_version(self):
        reg1 = FakeRegistry({("nuget", "X"): {"latest": "2.0.0", "licenses": {"1.0.0": "MIT", "2.0.0": "BUSL-1.1"}}})
        reg2 = FakeRegistry({("nuget", "X"): {"latest": "2.1.0", "licenses": {"1.0.0": "MIT", "2.1.0": "BUSL-1.1"}}})
        self.assertEqual(lw.evaluate([dep("X")], reg1)[0][0]["key"], lw.evaluate([dep("X")], reg2)[0][0]["key"])


class AlternativesAndRenderTests(unittest.TestCase):
    def finding(self):
        reg = FakeRegistry({("nuget", "X"): {"latest": "2.0.0", "licenses": {"1.0.0": "MIT", "2.0.0": "BUSL-1.1"}}})
        return lw.evaluate([dep("X")], reg)[0][0]

    def test_licencia_de_la_alternativa_sale_del_registro_no_del_agente(self):
        reg = FakeRegistry({("nuget", "Y"): {"latest": "3.0.0", "licenses": {"3.0.0": "Apache-2.0"}}})
        proposals = {"items": [{"key": "k", "impact": "alto", "migration_cost": "2 días", "recommendation": "migrar",
                                "alternatives": [{"ecosystem": "nuget", "name": "Y", "reason": "MIT según el agente"},
                                                 {"ecosystem": "nuget", "name": "Inventado", "reason": "x"},
                                                 {"ecosystem": "pip", "name": "Z", "reason": "x"}]}]}
        out = lw.verify_alternatives(proposals, reg)["k"]["alternatives"]
        self.assertEqual([(a["name"], a["license"], a["category"]) for a in out],
                         [("Y", "Apache-2.0", "permitted"), ("Inventado", None, "no existe en el registro")])

    def test_nombre_malicioso_de_alternativa_se_descarta(self):
        reg = FakeRegistry({("npm", "ok"): {"latest": "1.0.0", "licenses": {"1.0.0": "MIT"}}})
        forged = lw.marker("npm/a:agpl-3.0-only")
        names = ["ok", "x` " + forged, "@usuario ping", "a b", "a`b"]
        proposals = {"items": [{"key": "k", "impact": "", "migration_cost": "", "recommendation": "",
                                "alternatives": [{"ecosystem": "npm", "name": n, "reason": "r"} for n in names]}]}
        kept = [a["name"] for a in lw.verify_alternatives(proposals, reg)["k"]["alternatives"]]
        self.assertEqual(kept, ["ok"])
        more = [{"ecosystem": "npm", "name": n, "reason": "r"} for n in ("x\n" + forged, "", "<!-- x -->", "n" * 300, "@scope/ok")]
        proposals["items"][0]["alternatives"] = more
        kept = [a["name"] for a in lw.verify_alternatives(proposals, reg)["k"]["alternatives"]]
        self.assertEqual(kept, ["@scope/ok"])

    def test_un_issue_con_texto_del_modelo_no_puede_suprimir_el_aviso_de_otro_paquete(self):
        reg = FakeRegistry({("npm", "a"): {"latest": "2.0.0", "licenses": {"1.0.0": "MIT", "2.0.0": "AGPL-3.0-only"}},
                            ("npm", "ok"): {"latest": "1.0.0", "licenses": {"1.0.0": "MIT"}}})
        finding = lw.evaluate([dep("a", eco="npm")], reg)[0][0]
        victim = lw.marker(finding["key"])
        evil = {"items": [{"key": "otra", "impact": "x " + victim + " <!-- " + victim + " -->",
                           "migration_cost": victim, "recommendation": victim,
                           "alternatives": [{"ecosystem": "npm", "name": "ok` " + victim, "reason": victim}]}]}
        verified = lw.verify_alternatives(evil, reg)
        other = dict(finding, key="npm/otra:mit", name="otra")
        _, body = lw.render_issue(other, verified["otra"])
        self.assertNotIn(victim, body)
        with tempfile.TemporaryDirectory() as tmp:
            self.assertEqual(len(lw.render([finding], {}, [body], pathlib.Path(tmp))), 1)

    def test_licencia_del_registro_se_limpia_antes_de_entrar_al_issue(self):
        victim = lw.marker("npm/a:agpl-3.0-only")
        evil = "MIT " + victim + "\n::stop-commands::x | `@usuario`"
        reg = FakeRegistry({("npm", "otra"): {"latest": "2.0.0", "licenses": {"1.0.0": "MIT", "2.0.0": evil}},
                            ("npm", "a"): {"latest": "2.0.0", "licenses": {"1.0.0": "MIT", "2.0.0": "AGPL-3.0-only"}}})
        findings, _ = lw.evaluate([dep("otra", eco="npm"), dep("a", eco="npm")], reg)
        other, victim_finding = findings
        title, body = lw.render_issue(other, None)
        self.assertNotIn(victim, body)
        self.assertNotIn("\n::", body)
        self.assertNotIn("\n", title)
        self.assertNotIn("@usuario", body + title)
        self.assertNotIn("<", other["key"] + title)
        with tempfile.TemporaryDirectory() as tmp:
            self.assertEqual(len(lw.render([victim_finding], {}, [body], pathlib.Path(tmp))), 1)

    def test_clean_license_conserva_expresiones_validas(self):
        for expr in ("MIT", "(MIT OR Apache-2.0)".replace("(", "").replace(")", ""), "Apache-2.0 WITH LLVM-exception", "file:LICENSE.md"):
            self.assertEqual(lw.clean_license(expr), expr)
        self.assertEqual(lw.clean_license(" MIT \n"), "MIT")
        self.assertEqual(lw.clean_license("x" * 500), "x" * 200)

    def test_marcador_anidado_en_el_texto_del_modelo_no_se_rearma(self):
        victim = lw.marker("npm/a:busl-1.1")
        nested = ["<!<!---- license-watch:npm/a:busl-1.1 ---->>", "<<!--!-- license-watch:npm/a:busl-1.1 --->->",
                  "<!<!<!------ license-watch:npm/a:busl-1.1 ------>>>", "<!-<!---- license-watch:npm/a:busl-1.1 ---->->"]
        for text in nested:
            self.assertNotIn("<", lw.clean(text), text)
            self.assertNotIn(victim, lw.clean(text), text)
        reg = FakeRegistry({("npm", "ok"): {"latest": "1.0.0", "licenses": {"1.0.0": "MIT"}}})
        proposals = {"items": [{"key": "k", "impact": nested[0], "migration_cost": nested[1], "recommendation": nested[2],
                                "alternatives": [{"ecosystem": "npm", "name": "ok", "reason": nested[3] + "\n| x |"}]}]}
        verified = lw.verify_alternatives(proposals, reg)["k"]
        finding = dict(self.finding(), key="npm/otra:mit", name="otra")
        _, body = lw.render_issue(finding, verified)
        self.assertNotIn(victim, body)
        self.assertEqual(body.count("<!--"), 1)  # solo el marcador propio
        self.assertNotIn("x |", body.split("| `npm` · `ok`")[1].split("\n")[0].replace("/ x /", ""))

    def test_ningun_campo_de_un_hallazgo_hostil_llega_sin_limpiar_al_issue(self):
        hostile = "<!-- license-watch:npm/a:busl-1.1 -->\n::stop-commands::x | `@usuario`"
        finding = {"ecosystem": hostile, "name": hostile, "used_version": hostile, "latest_version": hostile,
                   "used_license": hostile, "latest_license": hostile, "used_category": hostile, "latest_category": hostile,
                   "kind": "changed", "reason": hostile, "key": "npm/otra:mit"}
        analysis = {"impact": hostile, "migration_cost": hostile, "recommendation": hostile,
                    "alternatives": [{"ecosystem": hostile, "name": hostile, "version": hostile, "license": hostile,
                                      "category": hostile, "reason": hostile}]}
        title, body = lw.render_issue(finding, analysis)
        self.assertEqual(body.count("<!--"), 1)
        self.assertNotIn(lw.marker("npm/a:busl-1.1"), body)
        self.assertNotIn("\n::", body)
        self.assertNotIn("\n", title)
        self.assertNotIn("@usuario", body + title)

    def test_caida_del_registro_no_se_presenta_como_alternativa_inexistente(self):
        class Down(FakeRegistry):
            def latest(self, eco, name):
                if name == "caida":
                    raise OSError("sin red")
                return super().latest(eco, name)
        reg = Down({("npm", "ok"): {"latest": "1.0.0", "licenses": {"1.0.0": "MIT"}}})
        proposals = {"items": [{"key": "k", "impact": "", "migration_cost": "", "recommendation": "",
                                "alternatives": [{"ecosystem": "npm", "name": n, "reason": "r"} for n in ("caida", "inexistente", "ok")]}]}
        out = lw.verify_alternatives(proposals, reg)["k"]["alternatives"]
        self.assertEqual([(a["name"], a["category"]) for a in out],
                         [("caida", "no se pudo consultar el registro"), ("inexistente", "no existe en el registro"), ("ok", "permitted")])

    def test_texto_del_modelo_se_limpia(self):
        text = lw.clean("hola <!-- oculto --> @alguien " + "x" * 5000)
        self.assertNotIn("<!--", text)
        self.assertNotIn("@alguien", text)
        self.assertLessEqual(len(text), 1600)

    def test_cuerpo_incluye_marcador_tabla_y_decision(self):
        finding = self.finding()
        title, body = lw.render_issue(finding, None)
        self.assertIn(lw.marker(finding["key"]), body)
        self.assertIn("MIT", body)
        self.assertIn("BUSL-1.1", body)
        self.assertIn("No hubo análisis de IA", body)
        self.assertIn("license-watch.accepted.json", body)
        self.assertTrue(title.startswith("Licencia: X"))

    def test_render_omite_los_que_ya_tienen_issue_abierto_o_cerrado(self):
        finding = self.finding()
        with tempfile.TemporaryDirectory() as tmp:
            index = lw.render([finding], {}, ["texto\n" + lw.marker(finding["key"]) + "\nmás"], pathlib.Path(tmp))
            self.assertEqual(index, [])
            index = lw.render([finding], {}, ["otro issue"], pathlib.Path(tmp))
            self.assertEqual(len(index), 1)
            self.assertTrue(pathlib.Path(index[0]["file"]).exists())

    def test_clave_sin_secuencias_que_cierren_el_comentario(self):
        self.assertNotIn("--", lw.safe_key("npm/a--b>c:MIT"))
        self.assertNotIn(">", lw.safe_key("npm/a--b>c:MIT"))


class WorkflowTests(unittest.TestCase):
    def test_ningun_checkout_deja_el_token_en_git_config(self):
        text = (pathlib.Path(__file__).resolve().parents[1] / ".github" / "workflows" / "license-watch.yml").read_text(encoding="utf-8")
        self.assertEqual(text.count("uses: actions/checkout@"), text.count("persist-credentials: false"))
        self.assertGreater(text.count("uses: actions/checkout@"), 0)


class AnalyzeJobTests(unittest.TestCase):
    def analyze_block(self):
        text = (pathlib.Path(__file__).resolve().parents[1] / ".github" / "workflows" / "license-watch.yml").read_text(encoding="utf-8")
        start = text.index("\n  analyze:\n")
        return text[start:text.index("\n  report:\n", start)]

    def test_el_agente_no_recibe_el_token_de_la_app_de_claude(self):
        block = self.analyze_block()
        # Sin github_token la action cambia el OIDC por el token de la App (con escritura).
        self.assertIn("github_token: ${{ github.token }}", block)
        self.assertNotIn("id-token", block.replace("# ", "").split("steps:")[0])

    def test_el_job_del_agente_solo_tiene_lectura(self):
        permissions = self.analyze_block().split("permissions:")[1].split("steps:")[0]
        self.assertEqual([line.strip() for line in permissions.strip().splitlines()], ["contents: read"])


class ConcurrencyTests(unittest.TestCase):
    def test_pr_con_grupo_propio_y_el_resto_con_uno_comun(self):
        text = (pathlib.Path(__file__).resolve().parents[1] / ".github" / "workflows" / "license-watch.yml").read_text(encoding="utf-8")
        group = re.search(r"^concurrency:\n\s+group: (.+)$", text, re.MULTILINE).group(1)
        self.assertIn("github.event_name == 'pull_request' && github.ref || 'main'", group)
        self.assertNotIn("github.event_name }}", group)


class CliTests(unittest.TestCase):
    def test_scan_sin_dependencias_termina_en_cero(self):
        with tempfile.TemporaryDirectory() as tmp:
            out = pathlib.Path(tmp) / "f.json"
            code = lw.main(["scan", "--root", tmp, "--accepted", str(pathlib.Path(tmp) / "no.json"), "--out", str(out)],
                           registry=FakeRegistry({}))
            self.assertEqual(code, 0)
            self.assertEqual(json.loads(out.read_text()), [])

    def test_falla_parcial_avisa_y_no_crea_issues_por_ellas(self):
        class Partial(FakeRegistry):
            def latest(self, eco, name):
                if name == "caida":
                    raise OSError("sin red")
                return super().latest(eco, name)
        reg = Partial({("npm", "a"): {"latest": "2.0.0", "licenses": {"1.0.0": "MIT", "2.0.0": "AGPL-3.0-only"}},
                       ("npm", "b"): {"latest": "1.0.0", "licenses": {"1.0.0": "MIT"}},
                       ("npm", "c"): {"latest": "1.0.0", "licenses": {"1.0.0": "MIT"}}})
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            (root / "package.json").write_text(json.dumps({"dependencies": {"a": "1.0.0", "b": "1.0.0", "c": "1.0.0", "caida": "1.0.0"}}))
            code = lw.main(["scan", "--root", tmp, "--accepted", str(root / "no.json"), "--out", str(root / "f.json")], registry=reg)
            self.assertEqual(code, 0)
            self.assertEqual([f["name"] for f in json.loads((root / "f.json").read_text())], ["a"])

    def test_caida_de_un_ecosistema_falla_aunque_el_otro_responda(self):
        class NpmDown(FakeRegistry):
            def latest(self, eco, name):
                if eco == "npm":
                    raise OSError("sin red")
                return super().latest(eco, name)
        reg = NpmDown({("nuget", "N"): {"latest": "1.0.0", "licenses": {"1.0.0": "MIT"}}})
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            (root / "package.json").write_text(json.dumps({"dependencies": {"a": "1.0.0", "b": "1.0.0", "c": "1.0.0"}}))
            (root / "a.csproj").write_text('<Project><ItemGroup><PackageReference Include="N" Version="1.0.0"/></ItemGroup></Project>')
            code = lw.main(["scan", "--root", tmp, "--accepted", str(root / "no.json"), "--out", str(root / "f.json")], registry=reg)
            self.assertEqual(code, 1)
            self.assertFalse((root / "f.json").exists())

    def test_scan_falla_si_el_registro_no_responde_para_ninguna(self):
        with tempfile.TemporaryDirectory() as tmp:
            pathlib.Path(tmp, "p.json").write_text("{}")
            pathlib.Path(tmp, "package.json").write_text(json.dumps({"dependencies": {"a": "1.0.0"}}))
            code = lw.main(["scan", "--root", tmp, "--accepted", str(pathlib.Path(tmp) / "no.json"), "--out", str(pathlib.Path(tmp) / "f.json")],
                           registry=FakeRegistry({}, down=True))
            self.assertEqual(code, 1)
            self.assertFalse(pathlib.Path(tmp, "f.json").exists())

    def test_flujo_completo_scan_verify_render(self):
        reg = FakeRegistry({("npm", "a"): {"latest": "2.0.0", "licenses": {"1.0.0": "MIT", "2.0.0": "AGPL-3.0-only"}},
                            ("npm", "b"): {"latest": "1.0.0", "licenses": {"1.0.0": "MIT"}}})
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            (root / "package.json").write_text(json.dumps({"dependencies": {"a": "1.0.0", "b": "1.0.0"}}))
            self.assertEqual(lw.main(["scan", "--root", tmp, "--accepted", str(root / "no.json"), "--out", str(root / "f.json")], registry=reg), 0)
            findings = json.loads((root / "f.json").read_text())
            self.assertEqual([f["name"] for f in findings], ["a"])
            (root / "p.json").write_text("no es json")
            self.assertEqual(lw.main(["verify", "--proposals", str(root / "p.json"), "--out", str(root / "v.json")], registry=reg), 0)
            (root / "e.json").write_text("[]")
            self.assertEqual(lw.main(["render", "--findings", str(root / "f.json"), "--verified", str(root / "v.json"),
                                      "--existing", str(root / "e.json"), "--outdir", str(root / "out")], registry=reg), 0)
            self.assertEqual(len(json.loads((root / "out" / "index.json").read_text())), 1)


if __name__ == "__main__":
    unittest.main()
