// The namespaces are the ones of the real facial recognition SDKs on purpose: none of them is a package of this repository, so these local stand-ins declare a
// type in each namespace and rule 12 recognises them by the namespace (or, under a vision SDK, by a name that holds "Face"). Never executed.
namespace Azure.AI.Vision.Face
{
    /// <summary>A stand-in for the face client of Azure AI Vision.</summary>
    internal sealed class FaceClient
    {
        public int Detect(byte[] image) => image.Length;
    }
}

namespace Amazon.Rekognition
{
    /// <summary>A stand-in for the client of Amazon Rekognition.</summary>
    internal sealed class AmazonRekognitionClient
    {
        public int CompareFaces(byte[] source, byte[] target) => source.Length - target.Length;
    }
}

namespace Google.Cloud.Vision.V1
{
    /// <summary>A stand-in for the annotator of Google Cloud Vision (which detects faces).</summary>
    internal sealed class ImageAnnotatorClient
    {
        public int DetectFaces(byte[] image) => image.Length;
    }
}

namespace Azure.AI.Vision.ImageAnalysis
{
    /// <summary>A stand-in for image analysis without faces: not facial.</summary>
    internal sealed class ImageAnalysisClient
    {
        public int Analyze(byte[] image) => image.Length;
    }

    /// <summary>A stand-in for a type of the same SDK whose name holds Face: facial.</summary>
    internal sealed class FaceDetector
    {
        public int Count(byte[] image) => image.Length;
    }
}
