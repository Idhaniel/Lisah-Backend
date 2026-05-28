namespace Lisah.API.Dtos
{
    /// <summary>
    /// Standard wrapper for failed API responses.
    /// </summary>
    /// <typeparam name="TErr">Type of the error details (usually <see cref="string"/>).</typeparam>
    public sealed class ErrorResponseDto<TErr> : ApiResponseDto
    {
        public ErrorResponseDto()
        {
            Success = false;
        }

        /// <summary>Error message(s) describing why the request failed.</summary>
        public TErr Errors { get; init; }

        /// <inheritdoc/>
        public override int StatusCode { get; init; }
    }
}
