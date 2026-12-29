using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

/// <summary>Strict version-1 canonical JSON codec for one palace inventory reservation (or none).</summary>
public static class PalaceOrderReservationCodec
{
    public static string Serialize(PalaceInventoryReservation? reservation)
    {
        if (reservation is not null && !PalaceOrderInventoryReservationRules.IsValid(reservation))
            throw new ArgumentException("Invalid palace inventory reservation.", nameof(reservation));
        var obj = new JsonObject
        {
            ["version"] = 1L,
            ["reservation"] = reservation is null ? null : new JsonObject { ["orderId"] = reservation.OrderId, ["quantity"] = reservation.Quantity, ["inventoryVersion"] = reservation.InventoryVersion },
        };
        return obj.ToJsonString();
    }

    public static bool TryDeserialize(string? json, out PalaceInventoryReservation? reservation, out string? error)
    {
        reservation = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "palace-reservation-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "palace-reservation-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var seenReservation = false;
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (!names.Add(property.Name)) { error = "palace-reservation-schema-invalid"; return false; }
                if (property.Name == "version")
                {
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out version))
                    { error = "palace-reservation-schema-invalid"; return false; }
                }
                else if (property.Name == "reservation")
                {
                    seenReservation = true;
                    if (property.Value.ValueKind == JsonValueKind.Null) { reservation = null; }
                    else if (property.Value.ValueKind != JsonValueKind.Object || !TryReadReservation(property.Value, out reservation, out error)) return false;
                }
                else { error = "palace-reservation-schema-invalid"; return false; }
            }
            if (count != 2 || version != 1 || !seenReservation) { error = "palace-reservation-schema-invalid"; return false; }
            if (reservation is not null && !PalaceOrderInventoryReservationRules.IsValid(reservation)) { error = "palace-reservation-invalid"; return false; }
            return true;
        }
        catch (JsonException) { error = "palace-reservation-json-invalid"; return false; }
    }

    private static bool TryReadReservation(JsonElement element, out PalaceInventoryReservation? reservation, out string? error)
    {
        reservation = null; error = null;
        long orderId = 0, quantity = 0, inventoryVersion = 0; var seen = new HashSet<string>(StringComparer.Ordinal); int count = 0;
        foreach (var property in element.EnumerateObject())
        {
            count++;
            if (!seen.Add(property.Name)) { error = "palace-reservation-schema-invalid"; return false; }
            switch (property.Name)
            {
                case "orderId":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out orderId)) { error = "palace-reservation-schema-invalid"; return false; }
                    break;
                case "quantity":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out quantity)) { error = "palace-reservation-schema-invalid"; return false; }
                    break;
                case "inventoryVersion":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out inventoryVersion)) { error = "palace-reservation-schema-invalid"; return false; }
                    break;
                default: error = "palace-reservation-schema-invalid"; return false;
            }
        }
        if (count != 3) { error = "palace-reservation-schema-invalid"; return false; }
        if (orderId <= 0 || quantity <= 0 || inventoryVersion <= 0) { error = "palace-reservation-invalid"; return false; }
        reservation = new PalaceInventoryReservation(orderId, quantity, inventoryVersion);
        return true;
    }
}