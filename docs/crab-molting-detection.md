# Crab molting image detection

`POST /api/ai/analyze` accepts the existing `AiAnalyzeRequest` body. When it
contains a `mediaId` (or `videoId` alias), BE verifies the media and farm-area
scope, downloads the private image, and calls the separate
`CrabMoltingDetectionAI` service. The request must identify the image's box.

The AI service accepts JPEG, PNG, or WebP images up to 10 MB and returns the
predicted label, confidence, model version, and a protected URL for the
annotated image. BE stores that internal URL and exposes the image through
`GET /api/ai/detections/{detectionId}/image`. That endpoint checks the caller's
farm-area access and streams the image from the AI service without exposing the
service credential.

The AI service must persist its `artifacts` directory across restarts so
annotated images remain available.

Configure these server-side environment variables:

```text
CrabMoltingDetection__BaseUrl=https://<private-ai-service-origin>
CrabMoltingDetection__ApiKey=<random-secret-at-least-32-characters>
```

HTTP is accepted only for loopback development. Keep the key on BE and the AI
service; never expose it to mobile or browser clients. If the service or model
is unavailable, BE returns an explicit service-unavailable error and does not
fall back to the rules-based analysis.

Requests without media keep the existing rules-based behavior. The AI service
does not accept video. A trained model and labeled farm-image validation are
required before using detections operationally.
