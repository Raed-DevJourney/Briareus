using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Briareus.Samples.JsonSchema.NestedOrder;

/// <summary>Describes an order that ships to a single address.</summary>
public sealed class PurchaseOrder
{
    /// <summary>Gets the public order number.</summary>
    [JsonPropertyName("orderNumber")]
    public required string OrderNumber { get; init; }

    /// <summary>Gets the destination for the entire order.</summary>
    [JsonPropertyName("shippingAddress")]
    public required ShippingAddress ShippingAddress { get; init; }

    /// <summary>Gets the merchandise lines included in the order.</summary>
    [JsonPropertyName("items")]
    public required List<PurchaseOrderLine> Items { get; init; }

    /// <summary>Gets optional delivery instructions.</summary>
    [JsonPropertyName("notes")]
    public string? Notes { get; init; }
}

/// <summary>Describes the mailing destination for an order.</summary>
public sealed class ShippingAddress
{
    /// <summary>Gets the street address.</summary>
    [JsonPropertyName("street")]
    public required string Street { get; init; }

    /// <summary>Gets the destination city.</summary>
    [JsonPropertyName("city")]
    public required string City { get; init; }

    /// <summary>Gets the postal code as text so leading zeros are preserved.</summary>
    [JsonPropertyName("postalCode")]
    public required string PostalCode { get; init; }
}

/// <summary>Describes the quantity and price of one item in a purchase order.</summary>
public sealed class PurchaseOrderLine
{
    /// <summary>Gets the stock keeping unit for the merchandise.</summary>
    [JsonPropertyName("sku")]
    public required string Sku { get; init; }

    /// <summary>Gets the number of units requested.</summary>
    [JsonPropertyName("quantity")]
    [Range(1, 999)]
    public required int Quantity { get; init; }

    /// <summary>Gets the price for one unit in the order currency.</summary>
    [JsonPropertyName("unitPrice")]
    public required decimal UnitPrice { get; init; }
}
