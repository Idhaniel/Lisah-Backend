using System.Net;

namespace Lisah.API.Integrations.Quidax
{
    // <summary>
    /// Thrown when Quidax returns a non-success envelope or an unparseable body.
    /// Carries the HTTP status and raw body so callers can decide retry vs. permanent failure.
    /// </summary>
    public sealed class QuidaxException : Exception
    {
        public QuidaxException(string message, HttpStatusCode statusCode, string? rawBody = null, Exception? inner = null)
            : base(message, inner)
        {
            StatusCode = statusCode;
            RawBody = rawBody;
        }

        public HttpStatusCode StatusCode { get; }
        public string? RawBody { get; }

        /// <summary>True for statuses where retrying the same call could succeed later (transient).</summary>
        public bool IsTransient =>
            (int)StatusCode >= 500 || StatusCode == HttpStatusCode.RequestTimeout || StatusCode == HttpStatusCode.TooManyRequests;
    }
}
