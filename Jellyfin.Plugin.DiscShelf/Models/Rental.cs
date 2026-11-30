using System;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// Where a rental is in its life.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RentalStatus>))]
public enum RentalStatus
{
    /// <summary>Rented: the disc is with the renter. Renting needs no approval.</summary>
    Out,

    /// <summary>The disc came back.</summary>
    Returned,
}

/// <summary>
/// One rental of a disc.
/// </summary>
public class Rental
{
    /// <summary>Gets or sets the rental id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the disc id.</summary>
    public Guid DiscId { get; set; }

    /// <summary>Gets or sets the disc title at the time of the request.</summary>
    public string DiscTitle { get; set; } = string.Empty;

    /// <summary>Gets or sets the disc format at the time of the request.</summary>
    public string DiscFormat { get; set; } = string.Empty;

    /// <summary>Gets or sets the Jellyfin user who is renting.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the user's name.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Gets or sets the status.</summary>
    public RentalStatus Status { get; set; } = RentalStatus.Out;

    /// <summary>Gets or sets the rental length in days.</summary>
    public int Days { get; set; }

    /// <summary>Gets or sets the price (0 = free).</summary>
    public decimal Price { get; set; }

    /// <summary>Gets or sets a value indicating whether the price has been paid.</summary>
    public bool Paid { get; set; }

    /// <summary>Gets or sets the renter's note.</summary>
    public string? Note { get; set; }

    /// <summary>Gets or sets when it was rented.</summary>
    public DateTime RentedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Gets or sets when it is due back.</summary>
    public DateTime DueAt { get; set; }

    /// <summary>Gets or sets when it was returned.</summary>
    public DateTime? ReturnedAt { get; set; }

    /// <summary>Gets or sets who marked it returned ("renter" or "owner").</summary>
    public string? ReturnedBy { get; set; }

    /// <summary>Gets a value indicating whether the disc is still out.</summary>
    [JsonIgnore]
    public bool IsActive => Status == RentalStatus.Out;

    /// <summary>Gets a value indicating whether the disc is late.</summary>
    public bool IsOverdue => Status == RentalStatus.Out && DueAt < DateTime.UtcNow;
}
