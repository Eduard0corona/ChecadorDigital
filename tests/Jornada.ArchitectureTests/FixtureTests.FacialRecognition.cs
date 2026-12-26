using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>Rule 12 (BLK-F1-023; D11, ADR-007 §5, RF-VER-008 CA2): the module that holds the selfies never reaches a facial recognition service.</summary>
public partial class FixtureTests
{
    private const string FaceFixture = Fixtures.FaceViolator + ".SelfieSender";

    [Fact]
    public void R12_reports_each_facial_sdk_by_namespace_and_a_face_type_of_a_vision_sdk()
    {
        var violations = ArchitectureRules.NoFacialRecognition(Fixtures.Subject(Fixtures.FaceViolator), Fixtures.FaceViolator);

        violations.ShouldReport($"R12 {FaceFixture} ({Fixtures.FaceViolator}) depends on Azure.AI.Vision.Face.FaceClient", "never reaches a facial recognition service", "D11");
        violations.ShouldReport(FaceFixture, "Amazon.Rekognition.AmazonRekognitionClient");
        violations.ShouldReport(FaceFixture, "Google.Cloud.Vision.V1.ImageAnnotatorClient");
        violations.ShouldReport(FaceFixture, "Azure.AI.Vision.ImageAnalysis.FaceDetector");
        violations.ShouldNotReport("ImageAnalysisUser");
        violations.ShouldNotReport("ImageAnalysisClient");
    }

    [Fact]
    public void R12_only_the_face_verification_evaluator_and_its_lambdas_use_the_facial_port()
    {
        var violations = ArchitectureRules.NoFacialRecognition(Fixtures.Subject(Fixtures.FaceViolator), Fixtures.FaceViolator);

        violations.ShouldReport($"R12 {Fixtures.FaceViolator}.SelfieEvidenceEvaluator", "IFaceVerificationProvider", "only FaceVerificationEvaluator uses the facial port");
        violations.ShouldNotReport($"{Fixtures.FaceViolator}.FaceVerificationEvaluator");
    }

    [Fact]
    public void R12_a_clean_module_reports_nothing_and_a_module_that_is_not_inspected_is_a_vacuous_rule()
    {
        ArchitectureRules.NoFacialRecognition(Fixtures.Subject(Fixtures.Clean, Fixtures.CleanContracts), Fixtures.Clean).ShouldBeNone("Rule 12 on the clean fixture");
        ArchitectureRules.NoFacialRecognition(Fixtures.Subject(Fixtures.Clean), Fixtures.FaceViolator).ShouldReport("R12 no assembly of Jornada.Modules.FxFaceViolator");
        ArchitectureRules.NoFacialRecognition(Fixtures.Subject(Fixtures.FaceViolator), "Jornada.Modules.FxFace").ShouldReport("R12 no assembly");
    }

    [Fact]
    public void R12_reads_the_packages_and_projects_of_the_project_file_ignoring_case_and_lists()
    {
        var violations = ArchitectureRules.NoFacialRecognitionOfProjectFile(
            "Jornada.Modules.TimeTracking",
            Project("""
                <PackageReference Include="azure.ai.vision.face" />
                <PackageReference Include="Azure.Core; AWSSDK.Rekognition" />
                <PackageReference Include="Microsoft.Azure.CognitiveServices.Vision.Face" />
                <PackageReference Include="Google.Cloud.Vision.V1" />
                <PackageReference Include="Azure.AI.Vision.ImageAnalysis" />
                <ProjectReference Include="..\Microsoft.ProjectOxford.Face\Microsoft.ProjectOxford.Face.csproj" />
                """));

        violations.ShouldReport("R12 the project of Jornada.Modules.TimeTracking declares <PackageReference> azure.ai.vision.face");
        violations.ShouldReport("<PackageReference> AWSSDK.Rekognition");
        violations.ShouldReport("<PackageReference> Microsoft.Azure.CognitiveServices.Vision.Face");
        violations.ShouldReport("<PackageReference> Google.Cloud.Vision.V1");
        violations.ShouldReport("<ProjectReference> Microsoft.ProjectOxford.Face");
        violations.ShouldNotReport("Azure.Core");
        violations.ShouldNotReport("ImageAnalysis");
        violations.Count.ShouldBe(5);
    }
}
