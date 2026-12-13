using System.Globalization;

namespace CalendarPadding.Calendars.Graph;

// Sends the request again, up to GraphMaxRetries times: a GET after a status in getRetryStatuses or an answer retryGet
// accepts, any other method only after a 429 or a 503 with a Retry-After header, so a write the server may have applied is
// not sent twice. The wait is the Retry-After header (seconds or a date), or GraphRetryDelaySeconds doubled on each attempt,
// capped at GraphMaxRetryDelaySeconds. Each attempt, including reading its body, has attemptTimeout; the waits between
// attempts do not count toward it.
public sealed class GraphRetryHandler(
    TimeProvider time,
    Func<TimeSpan, CancellationToken, Task> delay,
    TimeSpan attemptTimeout,
    IReadOnlyCollection<int> getRetryStatuses,
    Func<HttpResponseMessage, CancellationToken, Task<bool>>? retryGet = null) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var response = await SendAttemptAsync(request, ct);
        for (var attempt = 1; attempt <= Constants.GraphMaxRetries && await ShouldRetryAsync(request, response, ct); attempt++)
        {
            var wait = RetryDelay(response, attempt);
            response.Dispose();
            await delay(wait, ct);
            request.Headers.Remove(Constants.GraphRetryAttemptHeader);
            request.Headers.Add(Constants.GraphRetryAttemptHeader, attempt.ToString(CultureInfo.InvariantCulture));
            response = await SendAttemptAsync(request, ct);
        }
        return response;
    }

    // Throws TaskCanceledException with an inner TimeoutException when the attempt runs out of time, as HttpClient does
    // for its own timeout, and the error of ReadLimits when the body is larger than MaxCalendarResponseBytes.
    private async Task<HttpResponseMessage> SendAttemptAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var timeout = new CancellationTokenSource(attemptTimeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        HttpResponseMessage? response = null;
        try
        {
            response = await base.SendAsync(request, linked.Token);
            if (response.Content.Headers.ContentLength > Constants.MaxCalendarResponseBytes)
            {
                throw ReadLimits.TooLarge(Constants.MaxCalendarResponseBytes);
            }
            await response.Content.LoadIntoBufferAsync(Constants.MaxCalendarResponseBytes, linked.Token);
            return response;
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            response?.Dispose();
            throw ReadLimits.TooLarge(Constants.MaxCalendarResponseBytes);
        }
        catch (OperationCanceledException ex) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            response?.Dispose();
            var message = $"The request was canceled after {attemptTimeout.TotalSeconds} seconds without an answer.";
            throw new TaskCanceledException(message, new TimeoutException(message, ex));
        }
        catch
        {
            response?.Dispose();
            throw;
        }
    }

    private async Task<bool> ShouldRetryAsync(HttpRequestMessage request, HttpResponseMessage response, CancellationToken ct)
    {
        var status = (int)response.StatusCode;
        if (request.Method == HttpMethod.Get)
        {
            return getRetryStatuses.Contains(status) || (retryGet is not null && await retryGet(response, ct));
        }
        return status == Constants.GraphTooManyRequestsStatus
            || (status == Constants.GraphServiceUnavailableStatus
                && response.Headers.Contains(Constants.GraphRetryAfterHeader));
    }

    private TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        double seconds;
        if (response.Headers.TryGetValues(Constants.GraphRetryAfterHeader, out var values))
        {
            var value = values.FirstOrDefault();
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var after))
            {
                seconds = after;
            }
            else if (DateTimeOffset.TryParseExact(
                value,
                CultureInfo.InvariantCulture.DateTimeFormat.RFC1123Pattern,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var at))
            {
                seconds = (at - time.GetUtcNow()).TotalSeconds;
            }
            else
            {
                seconds = Constants.GraphRetryDelaySeconds;
            }
        }
        else
        {
            seconds = Constants.GraphRetryDelaySeconds * Math.Pow(2, attempt - 1);
        }
        return TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Constants.GraphMaxRetryDelaySeconds));
    }
}
