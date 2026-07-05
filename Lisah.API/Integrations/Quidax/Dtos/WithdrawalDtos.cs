using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Quidax.Dtos
{
    /// <summary>
    /// Body of POST /users/{user_id}/withdraws. When fund_uid is a Quidax sub-account/user id the
    /// withdrawal is an INTERNAL transfer (off-chain, instant, no network fee) — this is how we move
    /// crypto master→sub after a buy and sweep NGN sub→master after a sell. `reference` must be
    /// unique and is our idempotency anchor: a retried call with the same reference is rejected by
    /// Quidax instead of paying twice.
    /// </summary>
    public sealed record CreateWithdrawalRequest(
        [property: JsonPropertyName("currency")] string Currency,

        [property: JsonPropertyName("amount")] string Amount,

        /// <summary>Quidax user/sub-account id for internal transfers, or an external crypto address.</summary>
        [property: JsonPropertyName("fund_uid")] string FundUid,

        [property: JsonPropertyName("reference")] string Reference,

        [property: JsonPropertyName("transaction_note")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? TransactionNote = null,

        [property: JsonPropertyName("narration")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? Narration = null,

        /// <summary>Blockchain network — only for EXTERNAL withdrawals; omit for internal transfers.</summary>
        [property: JsonPropertyName("network")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? Network = null);

    public sealed record WithdrawalData(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("reference")] string? Reference,
        [property: JsonPropertyName("currency")] string? Currency,
        [property: JsonPropertyName("amount")] string? Amount,
        [property: JsonPropertyName("fee")] string? Fee,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("created_at")] string? CreatedAt);
}
