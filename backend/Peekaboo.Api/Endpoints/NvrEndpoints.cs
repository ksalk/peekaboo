using System.Globalization;
using Peekaboo.Api.Cameras;
using Peekaboo.Api.Hikvision;
using Peekaboo.Api.Isapi;
using Peekaboo.Api.Nvrs;
using Peekaboo.Api.Streaming;

namespace Peekaboo.Api.Endpoints;

public static class NvrEndpoints
{
    private const string UnsavedProbeId = "unsaved-probe";

    public static IEndpointRouteBuilder MapNvrEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/nvrs")
            .RequireAuthorization();

        group.MapGet("/", (NvrService nvrs) => Results.Ok(nvrs.List()));
        group.MapGet("/{id}", (string id, NvrService nvrs) =>
        {
            var nvr = nvrs.Get(id);
            return nvr is null ? Results.NotFound() : Results.Ok(nvr);
        });
        group.MapPost("/", CreateNvr);
        group.MapPost("/probe", ProbeNvr);
        group.MapPut("/{id}", UpdateNvr);
        group.MapDelete("/{id}", DeleteNvr);
        group.MapPost("/{id}/probe", ProbeSavedNvr);
        group.MapGet("/{id}/clock", GetClock);
        group.MapGet("/{id}/discovery", DiscoverCameras);

        group.MapPost("/{id}/cameras", CreateCamera);
        group.MapPost("/{id}/cameras/import", ImportCameras);
        group.MapPut("/{id}/cameras/{cameraId}", UpdateCamera);
        group.MapDelete("/{id}/cameras/{cameraId}", DeleteCamera);

        return app;
    }

    private static async Task<IResult> ProbeNvr(
        NvrProbeRequest request,
        INvrProbeService probes,
        CancellationToken cancellationToken)
    {
        var baseUrlError = NvrValidation.BaseUrlError(request.BaseUrl);
        if (baseUrlError is not null)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: baseUrlError);
        }

        var result = await probes.ProbeAsync(
            UnsavedProbeId,
            NvrValidation.NormalizeBaseUrl(request.BaseUrl!),
            cancellationToken);
        return Results.Ok(result);
    }

    private static async Task<IResult> ProbeSavedNvr(
        string id,
        NvrService nvrs,
        INvrProbeService probes,
        CancellationToken cancellationToken)
    {
        var nvr = nvrs.Get(id);
        if (nvr is null)
        {
            return Results.NotFound();
        }

        var result = await probes.ProbeAsync(nvr.Id, nvr.BaseUrl, cancellationToken);
        return Results.Ok(result);
    }

    private static async Task<IResult> DiscoverCameras(
        string id,
        NvrService nvrs,
        ICameraDiscoveryService discovery,
        ILogger<CameraDiscoveryService> logger,
        CancellationToken cancellationToken)
    {
        var nvr = nvrs.Get(id);
        if (nvr is null)
        {
            return Results.NotFound();
        }

        try
        {
            return Results.Ok(await discovery.DiscoverAsync(nvr, cancellationToken));
        }
        catch (IsapiException exception)
        {
            logger.LogWarning(
                exception,
                "Camera discovery for NVR {NvrId} failed with {FailureKind}",
                id,
                exception.Kind);

            return MapDiscoveryFailure(exception);
        }
    }

    private static async Task<IResult> ImportCameras(
        string id,
        CameraImportRequest request,
        NvrService nvrs,
        ICameraImportService imports,
        ILogger<CameraImportService> logger,
        CancellationToken cancellationToken)
    {
        if (request.ChannelIds is null || request.ChannelIds.Count == 0)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Select at least one camera to import.");
        }

        if (request.ChannelIds.Count > 512)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "At most 512 cameras can be imported at once.");
        }

        if (request.ChannelIds.Any(channelId => channelId < 1))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Channel IDs must be positive.");
        }

        var nvr = nvrs.Get(id);
        if (nvr is null)
        {
            return Results.NotFound();
        }

        try
        {
            return Results.Ok(await imports.ImportAsync(
                nvr,
                request.ChannelIds,
                cancellationToken));
        }
        catch (IsapiException exception)
        {
            logger.LogWarning(
                exception,
                "Camera import for NVR {NvrId} failed with {FailureKind}",
                id,
                exception.Kind);

            return MapDiscoveryFailure(exception);
        }
    }

    private static IResult MapDiscoveryFailure(IsapiException exception) =>
        exception.Kind switch
        {
            IsapiFailureKind.BadRequest => Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: exception.Message),
            IsapiFailureKind.Timeout => Results.Problem(
                statusCode: StatusCodes.Status504GatewayTimeout,
                title: "The NVR did not answer the camera discovery request in time."),
            IsapiFailureKind.Unauthorized => Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "The NVR rejected the ISAPI camera discovery request. Check " +
                       "CAMERA_USERNAME, CAMERA_PASSWORD, and the NVR user's permissions."),
            IsapiFailureKind.NotFound => Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "The NVR does not expose the ISAPI camera discovery endpoints. " +
                       "Check the NVR address and firmware."),
            IsapiFailureKind.Unreachable => Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Could not reach the NVR ISAPI service."),
            IsapiFailureKind.InvalidResponse => Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "The NVR returned an invalid camera discovery response."),
            _ => Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "The NVR reported an error while discovering cameras."),
        };

    private static IResult CreateNvr(NvrRequest request, NvrService nvrs)
    {
        var validation = ValidateNvr(request);
        if (validation is not null)
        {
            return validation;
        }

        var nvr = nvrs.Create(
            request.Name!.Trim(),
            NvrValidation.NormalizeBaseUrl(request.BaseUrl!),
            request.Transport ?? NvrTransports.Rtsp,
            request.SdkPort ?? NvrTransports.DefaultSdkPort,
            NvrValidation.NormalizeTimeZone(request.TimeZone));

        return Results.Created($"/api/nvrs/{nvr.Id}", nvr);
    }

    private static async Task<IResult> UpdateNvr(
        string id,
        NvrRequest request,
        NvrService nvrs,
        CameraService cameras,
        StreamManager streams,
        IsapiEndpointResolver isapiEndpoints,
        HikvisionConnectionPool hikvisionConnections,
        INvrClockResolver clocks)
    {
        var validation = ValidateNvr(request);
        if (validation is not null)
        {
            return validation;
        }

        var existing = nvrs.Get(id);
        if (existing is null)
        {
            return Results.NotFound();
        }

        var updated = nvrs.Update(
            id,
            request.Name!.Trim(),
            NvrValidation.NormalizeBaseUrl(request.BaseUrl!),
            request.Transport ?? existing.Transport,
            request.SdkPort ?? existing.SdkPort,
            request.TimeZone);

        if (updated is null)
        {
            return Results.NotFound();
        }

        var baseUrlChanged = !string.Equals(
            existing.BaseUrl,
            updated.BaseUrl,
            StringComparison.Ordinal);
        var transportChanged = existing.Transport != updated.Transport;
        var sdkPortChanged = existing.SdkPort != updated.SdkPort &&
            (existing.Transport == NvrTransports.HikvisionSdk ||
             updated.Transport == NvrTransports.HikvisionSdk);
        var timeZoneChanged = !string.Equals(
            existing.TimeZone,
            updated.TimeZone,
            StringComparison.Ordinal);

        if (baseUrlChanged || timeZoneChanged)
        {
            clocks.Invalidate(id);
        }

        if (baseUrlChanged || transportChanged || sdkPortChanged)
        {
            var cameraIds = cameras.ListCameraIdsForNvr(id);
            await streams.StopCamerasAsync(cameraIds, "The NVR configuration was updated.");

            if (baseUrlChanged)
            {
                isapiEndpoints.Invalidate(id, existing.BaseUrl);
                isapiEndpoints.Invalidate(id, updated.BaseUrl);
            }

            if (existing.Transport == NvrTransports.HikvisionSdk ||
                updated.Transport == NvrTransports.HikvisionSdk)
            {
                await hikvisionConnections.InvalidateAsync(id);
            }
        }

        return Results.Ok(updated);
    }

    private static async Task<IResult> DeleteNvr(
        string id,
        NvrService nvrs,
        StreamManager streams,
        IsapiEndpointResolver isapiEndpoints,
        HikvisionConnectionPool hikvisionConnections,
        INvrClockResolver clocks)
    {
        var existing = nvrs.Get(id);
        var cameraIds = nvrs.Delete(id);
        if (cameraIds is null)
        {
            return Results.NotFound();
        }

        clocks.Invalidate(id);
        await streams.StopCamerasAsync(cameraIds, "The NVR was deleted.");

        if (existing is not null)
        {
            isapiEndpoints.Invalidate(id, existing.BaseUrl);

            if (existing.Transport == NvrTransports.HikvisionSdk)
            {
                await hikvisionConnections.InvalidateAsync(id);
            }
        }

        return Results.NoContent();
    }

    private static IResult CreateCamera(
        string id,
        CameraRequest request,
        NvrService nvrs,
        CameraService cameras)
    {
        if (nvrs.Get(id) is null)
        {
            return Results.NotFound();
        }

        var validation = ValidateCamera(request);
        if (validation is not null)
        {
            return validation;
        }

        var camera = cameras.Create(
            id,
            request.Name!.Trim(),
            CameraValidation.NormalizeStreamId(request.MainStreamId!),
            CameraValidation.NormalizeStreamId(request.SubStreamId!));

        return camera is null
            ? Results.NotFound()
            : Results.Created($"/api/nvrs/{id}/cameras/{camera.Id}", camera);
    }

    private static async Task<IResult> UpdateCamera(
        string id,
        string cameraId,
        CameraRequest request,
        NvrService nvrs,
        CameraService cameras,
        StreamManager streams)
    {
        if (nvrs.Get(id) is null)
        {
            return Results.NotFound();
        }

        var validation = ValidateCamera(request);
        if (validation is not null)
        {
            return validation;
        }

        var existing = cameras.Get(cameraId);
        if (existing is null || !string.Equals(existing.NvrId, id, StringComparison.Ordinal))
        {
            return Results.NotFound();
        }

        var updated = cameras.Update(
            id,
            cameraId,
            request.Name!.Trim(),
            CameraValidation.NormalizeStreamId(request.MainStreamId!),
            CameraValidation.NormalizeStreamId(request.SubStreamId!));

        if (updated is null)
        {
            return Results.NotFound();
        }

        if (!string.Equals(existing.MainStreamId, updated.MainStreamId, StringComparison.Ordinal) ||
            !string.Equals(existing.SubStreamId, updated.SubStreamId, StringComparison.Ordinal))
        {
            await streams.StopCameraAsync(cameraId, "The camera stream configuration was updated.");
        }

        return Results.Ok(updated);
    }

    private static async Task<IResult> DeleteCamera(
        string id,
        string cameraId,
        CameraService cameras,
        StreamManager streams)
    {
        if (!cameras.Delete(id, cameraId))
        {
            return Results.NotFound();
        }

        await streams.StopCameraAsync(cameraId, "The camera was deleted.");
        return Results.NoContent();
    }

    private static async Task<IResult> GetClock(
        string id,
        NvrService nvrs,
        INvrClockResolver clocks,
        CancellationToken cancellationToken)
    {
        var nvr = nvrs.Get(id);
        if (nvr is null)
        {
            return Results.NotFound();
        }

        var clock = await clocks.ResolveAsync(
            nvr.Id,
            nvr.BaseUrl,
            nvr.TimeZone,
            cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var offset = clock.TimeZone.GetUtcOffset(now.UtcDateTime);
        var localTime = new DateTimeOffset(clock.TimeZone.ToDeviceWallTime(now), offset);

        return Results.Ok(new NvrClockDto(
            nvr.Id,
            clock.TimeZone.Id,
            clock.Source,
            localTime.ToString("O", CultureInfo.InvariantCulture),
            (int)offset.TotalMinutes,
            clock.Error));
    }

    private static IResult? ValidateNvr(NvrRequest request)
    {
        var nameError = NvrValidation.NameError(request.Name);
        if (nameError is not null)
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: nameError);
        }

        var baseUrlError = NvrValidation.BaseUrlError(request.BaseUrl);
        if (baseUrlError is not null)
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: baseUrlError);
        }

        if (request.Transport is not null &&
            NvrValidation.TransportError(request.Transport) is { } transportError)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: transportError);
        }

        if (request.SdkPort is { } sdkPort &&
            NvrValidation.SdkPortError(sdkPort) is { } sdkPortError)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: sdkPortError);
        }

        if (NvrValidation.TimeZoneError(request.TimeZone) is { } timeZoneError)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: timeZoneError);
        }

        return null;
    }

    private static IResult? ValidateCamera(CameraRequest request)
    {
        var nameError = CameraValidation.NameError(request.Name);
        if (nameError is not null)
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: nameError);
        }

        var mainError = CameraValidation.StreamIdError(request.MainStreamId, "Main stream ID");
        if (mainError is not null)
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: mainError);
        }

        var subError = CameraValidation.StreamIdError(request.SubStreamId, "Sub stream ID");
        return subError is null
            ? null
            : Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: subError);
    }
}
