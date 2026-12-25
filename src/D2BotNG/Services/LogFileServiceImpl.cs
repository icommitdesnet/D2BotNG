using D2BotNG.Core.Protos;
using D2BotNG.Data;
using D2BotNG.Utilities;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;

namespace D2BotNG.Services;

public class LogFileServiceImpl : LogFileService.LogFileServiceBase
{
    private readonly LogFileCatalog _catalog;

    public LogFileServiceImpl(LogFileCatalog catalog)
    {
        _catalog = catalog;
    }

    public override async Task<ListLogFilesResponse> ListLogFiles(Empty request, ServerCallContext context)
    {
        var response = new ListLogFilesResponse();
        response.Files.AddRange((await _catalog.ListAsync()).Select(e => e.File));
        return response;
    }

    public override async Task<LogChunk> ReadLogFile(ReadLogFileRequest request, ServerCallContext context)
    {
        var path = await _catalog.ResolveAsync(request.Id) ?? throw RpcExceptions.NotFound("Log file", request.Id);

        try
        {
            return request.PositionCase switch
            {
                ReadLogFileRequest.PositionOneofCase.FromOffset => LogFileReader.ReadFrom(path, request.FromOffset),
                ReadLogFileRequest.PositionOneofCase.BeforeOffset => LogFileReader.ReadBefore(path, request.BeforeOffset),
                _ => LogFileReader.ReadTail(path)
            };
        }
        catch (FileNotFoundException)
        {
            // Rolled or cleaned up between the listing and the read.
            throw RpcExceptions.NotFound("Log file", request.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw RpcExceptions.FailedPrecondition($"Could not read the log file: {ex.Message}");
        }
    }
}
