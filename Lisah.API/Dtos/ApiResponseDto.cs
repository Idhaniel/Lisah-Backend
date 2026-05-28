namespace Lisah.API.Dtos
{
    /// <summary>
    /// Base class for every API response wrapper.
    /// </summary>
    public abstract class ApiResponseDto
    {
        /// <summary>Indicates whether the request succeeded.</summary>
        public bool Success { get; init; }

        /// <summary>HTTP status code of the response.</summary>
        public abstract int StatusCode { get; init; }
    }
}
