namespace Lisah.API.Dtos
{
    /// <summary>
    /// Standard wrapper for successful API responses.
    /// </summary>
    /// <typeparam name="TData">Type of the payload returned in <see cref="Data"/>.</typeparam>
    public sealed class SuccessResponseDto<TData> : ApiResponseDto
    {
        public SuccessResponseDto()
        {
            Success = true;
        }

        /// <summary>The actual data returned by the request.</summary>
        public TData Data { get; set; }

        /// <inheritdoc/>
        public override int StatusCode { get; init; }
    }
}
