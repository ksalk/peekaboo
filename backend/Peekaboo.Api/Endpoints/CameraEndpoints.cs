using Peekaboo.Api.Cameras;
using Peekaboo.Api.Isapi;
using Peekaboo.Api.Nvrs;

namespace Peekaboo.Api.Endpoints;

public static class CameraEndpoints
{
    private const string StreamInfoLoggerCategory = "Peekaboo.Api.Endpoints.CameraEndpoints";

    public static IEndpointRouteBuilder MapCameraEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/cameras")
            .RequireAuthorization();

        group.MapGet("/", (CameraService cameras) => Results.Ok(cameras.List()));
        group.MapGet("/{id}", (string id, CameraService cameras) =>
        {
            var camera = cameras.Get(id);
            return camera is null ? Results.NotFound() : Results.Ok(camera);
        });
        group.MapGet("/{id}/stream-info", GetStreamInfo);

        return app;
    }

    private static async Task<IResult> GetStreamInfo(
        string id,
        string? stream,
        CameraService cameras,
        NvrService nvrs,
        IIsapiStreamInfoClient streamInfo,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (!StreamEndpoints.TryParseStream(stream, out var cameraStream))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Stream must be 'main' or 'sub'.");
        }

        var camera = cameras.Get(id);
        if (camera is null)
        {
            return Results.NotFound();
        }

        var nvr = nvrs.Get(camera.NvrId);
        if (nvr is null)
        {
            return Results.NotFound();
        }

        var streamId = cameraStream == CameraStream.Main
            ? camera.MainStreamId
            : camera.SubStreamId;

        try
        {
            var info = await streamInfo.GetAsync(
                nvr.Id,
                nvr.BaseUrl,
                streamId,
                cancellationToken);

            return Results.Ok(ToDto(camera, nvr, cameraStream, streamId, info));
        }
        catch (IsapiException exception)
        {
            loggerFactory
                .CreateLogger(StreamInfoLoggerCategory)
                .LogWarning(
                    exception,
                    "Stream information for camera {CameraId} stream {StreamId} failed " +
                    "with {FailureKind}",
                    id,
                    streamId,
                    exception.Kind);

            return MapFailure(exception);
        }
    }

    private static CameraStreamInfoDto ToDto(
        CameraDto camera,
        NvrDto nvr,
        CameraStream stream,
        string streamId,
        IsapiStreamInfo info) =>
        new(
            camera.Id,
            camera.Name,
            nvr.Id,
            nvr.Name,
            nvr.Transport,
            stream == CameraStream.Main ? "main" : "sub",
            streamId,
            info.ChannelName,
            info.Enabled,
            info.VideoCodec,
            info.Width,
            info.Height,
            info.MaxFrameRate,
            info.BitrateMode,
            info.BitrateKbps,
            info.VbrLowerCapKbps,
            info.VbrUpperCapKbps,
            info.VbrAverageCapKbps,
            info.KeyFrameIntervalMs,
            info.GovLength,
            info.H264Profile,
            info.SmartCodecEnabled,
            info.AudioEnabled,
            info.AudioCodec,
            info.AudioBitRateKbps,
            info.AudioSamplingRateKHz,
            DateTimeOffset.UtcNow);

    private static IResult MapFailure(IsapiException exception) =>
        exception.Kind switch
        {
            IsapiFailureKind.BadRequest => Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: exception.Message),
            IsapiFailureKind.Timeout => Results.Problem(
                statusCode: StatusCodes.Status504GatewayTimeout,
                title: "The NVR did not answer the stream information request in time."),
            IsapiFailureKind.Unauthorized => Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "The NVR rejected the ISAPI stream information request. Check " +
                       "CAMERA_USERNAME, CAMERA_PASSWORD, and the NVR user's permissions."),
            IsapiFailureKind.NotFound => Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: exception.Message),
            IsapiFailureKind.Unreachable => Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Could not reach the NVR ISAPI service."),
            IsapiFailureKind.InvalidResponse => Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "The NVR returned an invalid stream information response."),
            // A 401 here would make the browser think its Peekaboo session expired.
            _ => Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "The NVR reported an error while reading stream information."),
        };
}
