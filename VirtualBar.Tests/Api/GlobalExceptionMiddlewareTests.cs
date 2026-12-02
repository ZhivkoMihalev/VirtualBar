using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using VirtualBar.Api.Middleware;

namespace VirtualBar.Tests.Api;

/// <summary>
/// How <see cref="GlobalExceptionMiddleware"/> answers an exception: a client that has gone away is not an error,
/// whichever exception reports it (#150); a client still connected gets a logged error and a <c>500</c>.
/// </summary>
public sealed class GlobalExceptionMiddlewareTests
{
    private sealed record LogEntry(LogLevel Level, string Message, Exception? Exception);

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add(new LogEntry(logLevel, formatter(state, exception), exception));
    }

    private static DefaultHttpContext NewContext(bool aborted)
    {
        var context = new DefaultHttpContext { RequestAborted = new CancellationToken(aborted) };
        context.Request.Method = "GET";
        context.Request.Path = "/api/offers/received";
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static string ReadBody(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return new StreamReader(context.Response.Body).ReadToEnd();
    }

    /// <summary>
    /// The SQL client reports a cancelled query with its own exception, not an <see cref="OperationCanceledException"/>
    /// (#150): with the client gone it is logged at Debug, with the exception, and no 500 is written.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_WhenClientAbortedAndOtherException_LogsDebugAndWritesNoResponse()
    {
        var logger = new ListLogger<GlobalExceptionMiddleware>();
        var exception = new InvalidOperationException("Operation cancelled by user.");
        var middleware = new GlobalExceptionMiddleware(_ => throw exception, logger);
        var context = NewContext(aborted: true);

        await middleware.InvokeAsync(context);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Same(exception, entry.Exception);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal(string.Empty, ReadBody(context));
    }

    [Fact]
    public async Task InvokeAsync_WhenClientAbortedAndOperationCanceled_LogsDebugAndWritesNoResponse()
    {
        var logger = new ListLogger<GlobalExceptionMiddleware>();
        var middleware = new GlobalExceptionMiddleware(_ => throw new OperationCanceledException(), logger);
        var context = NewContext(aborted: true);

        await middleware.InvokeAsync(context);

        Assert.Equal(LogLevel.Debug, Assert.Single(logger.Entries).Level);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal(string.Empty, ReadBody(context));
    }

    /// <summary>The same exception with the client still connected stays an error and a 500 (#150).</summary>
    [Fact]
    public async Task InvokeAsync_WhenClientConnectedAndException_LogsErrorAndWrites500()
    {
        var logger = new ListLogger<GlobalExceptionMiddleware>();
        var exception = new InvalidOperationException("Operation cancelled by user.");
        var middleware = new GlobalExceptionMiddleware(_ => throw exception, logger);
        var context = NewContext(aborted: false);

        await middleware.InvokeAsync(context);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(exception, entry.Exception);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.Contains("\"status\":500", ReadBody(context));
    }

    [Fact]
    public async Task InvokeAsync_WhenClientConnectedAndOperationCanceled_LogsErrorAndWrites500()
    {
        var logger = new ListLogger<GlobalExceptionMiddleware>();
        var middleware = new GlobalExceptionMiddleware(_ => throw new OperationCanceledException(), logger);
        var context = NewContext(aborted: false);

        await middleware.InvokeAsync(context);

        Assert.Equal(LogLevel.Error, Assert.Single(logger.Entries).Level);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
    }

    [Fact]
    public async Task InvokeAsync_WhenResponseAlreadyStarted_LogsErrorAndLeavesResponse()
    {
        var logger = new ListLogger<GlobalExceptionMiddleware>();
        var context = NewContext(aborted: false);
        var startedFeature = new StartedResponseFeature();
        context.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>(startedFeature);
        var middleware = new GlobalExceptionMiddleware(_ => throw new InvalidOperationException(), logger);

        await middleware.InvokeAsync(context);

        Assert.Equal(LogLevel.Error, Assert.Single(logger.Entries).Level);
        Assert.Equal(StatusCodes.Status200OK, startedFeature.StatusCode);
    }

    /// <summary>
    /// Together with the request log, as in the pipeline: an aborted request is not logged as an error or a 500 (#150).
    /// </summary>
    [Fact]
    public async Task Pipeline_WhenClientAbortedAndOtherException_LogsNoErrorAndNo500()
    {
        var exceptionLogger = new ListLogger<GlobalExceptionMiddleware>();
        var requestLogger = new ListLogger<RequestResponseLoggingMiddleware>();
        var exceptionMiddleware = new GlobalExceptionMiddleware(
            _ => throw new InvalidOperationException("Operation cancelled by user."),
            exceptionLogger);
        var requestMiddleware = new RequestResponseLoggingMiddleware(exceptionMiddleware.InvokeAsync, requestLogger);

        await requestMiddleware.InvokeAsync(NewContext(aborted: true));

        var entries = exceptionLogger.Entries.Concat(requestLogger.Entries).ToList();
        Assert.DoesNotContain(entries, entry => entry.Level >= LogLevel.Error);
        Assert.DoesNotContain(requestLogger.Entries, entry => entry.Message.Contains(" 500 "));
    }

    private sealed class StartedResponseFeature : Microsoft.AspNetCore.Http.Features.HttpResponseFeature
    {
        public override bool HasStarted => true;
    }
}
