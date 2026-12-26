namespace Jornada.Modules.FxFaceViolator;

/// <summary>Violates rule 12: sends a selfie to each facial service.</summary>
internal static class SelfieSender
{
    public static int ToAzure(byte[] selfie) => new Azure.AI.Vision.Face.FaceClient().Detect(selfie);

    public static int ToAmazon(byte[] selfie, byte[] enrolled) => new Amazon.Rekognition.AmazonRekognitionClient().CompareFaces(selfie, enrolled);

    public static int ToGoogle(byte[] selfie) => new Google.Cloud.Vision.V1.ImageAnnotatorClient().DetectFaces(selfie);

    public static int ToFaceOfAVisionSdk(byte[] selfie) => new Azure.AI.Vision.ImageAnalysis.FaceDetector().Count(selfie);
}

/// <summary>Uses a vision SDK without faces: rule 12 must not report it.</summary>
internal static class ImageAnalysisUser
{
    public static int Analyze(byte[] image) => new Azure.AI.Vision.ImageAnalysis.ImageAnalysisClient().Analyze(image);
}

/// <summary>The port of Phase 2 (ADR-007 §5).</summary>
internal interface IFaceVerificationProvider
{
    bool Verify(byte[] selfie);
}

/// <summary>The one type that may use the port (with consent, EIPD and the plan flag, Phase 2): rule 12 must not report it, nor its lambdas.</summary>
internal sealed class FaceVerificationEvaluator(IFaceVerificationProvider provider)
{
    public bool Evaluate(byte[] selfie) => provider.Verify(selfie);

    public Func<byte[], bool> Later() => selfie => provider.Verify(selfie);
}

/// <summary>Violates rule 12: the evaluator of the selfie as evidence uses the facial port.</summary>
internal sealed class SelfieEvidenceEvaluator(IFaceVerificationProvider provider)
{
    public bool Evaluate(byte[] selfie) => provider.Verify(selfie);
}
