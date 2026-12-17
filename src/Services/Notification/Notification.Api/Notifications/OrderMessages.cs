using System.Globalization;
using System.Net;
using System.Text;
using ShopScale.Contracts.Orders;
using ShopScale.NotificationService.Domain;
using ShopScale.NotificationService.Senders;

namespace ShopScale.NotificationService.Notifications;

/// <summary>
/// The words of the order emails and texts (D59). Each email has a plain-text and a small HTML part.
/// Everything that came from outside (names, product names, reasons) is HTML-encoded in the HTML
/// part, so a product called "&lt;script&gt;" shows as text instead of running in a mail app.
/// </summary>
public static class OrderMessages
{
    public static EmailMessage ConfirmedEmail(UserContact to, OrderConfirmed order)
    {
        var number = ShortNumber(order.OrderId);
        var subject = $"Your ShopScale order {number} is confirmed";
        var total = Money(order.TotalCents, order.Currency);

        var text = new StringBuilder()
            .AppendLine($"Hi {to.Name},")
            .AppendLine()
            .AppendLine($"Thank you for your order {number}. Your payment was received and the order is confirmed.")
            .AppendLine();
        foreach (var item in order.Items)
            text.AppendLine($"  {item.Qty} x {item.Name}  {Money(item.UnitPriceCents * item.Qty, order.Currency)}");
        text.AppendLine()
            .AppendLine($"Total: {total}")
            .AppendLine()
            .AppendLine("ShopScale");

        var rows = new StringBuilder();
        foreach (var item in order.Items)
        {
            rows.Append("<tr>")
                .Append($"<td>{Html(item.Name)}</td>")
                .Append($"<td style=\"text-align:right\">{item.Qty}</td>")
                .Append($"<td style=\"text-align:right\">{Html(Money(item.UnitPriceCents * item.Qty, order.Currency))}</td>")
                .Append("</tr>");
        }
        var html = Page(
            $"<p>Hi {Html(to.Name)},</p>" +
            $"<p>Thank you for your order <strong>{number}</strong>. Your payment was received and the order is confirmed.</p>" +
            "<table cellpadding=\"6\" style=\"border-collapse:collapse\">" +
            "<tr><th style=\"text-align:left\">Item</th><th>Qty</th><th style=\"text-align:right\">Price</th></tr>" +
            rows +
            $"<tr><td colspan=\"2\"><strong>Total</strong></td><td style=\"text-align:right\"><strong>{Html(total)}</strong></td></tr>" +
            "</table>");

        return new EmailMessage(to.Email, to.Name, subject, text.ToString(), html);
    }

    public static EmailMessage CancelledEmail(UserContact to, OrderCancelled order)
    {
        var number = ShortNumber(order.OrderId);
        var subject = $"Your ShopScale order {number} was cancelled";
        const string refund = "If any payment was taken for this order, it will be refunded.";

        var text = new StringBuilder()
            .AppendLine($"Hi {to.Name},")
            .AppendLine()
            .AppendLine($"Your order {number} was cancelled.")
            .AppendLine($"Reason: {order.Reason}")
            .AppendLine()
            .AppendLine(refund)
            .AppendLine()
            .AppendLine("ShopScale")
            .ToString();

        var html = Page(
            $"<p>Hi {Html(to.Name)},</p>" +
            $"<p>Your order <strong>{number}</strong> was cancelled.</p>" +
            $"<p>Reason: {Html(order.Reason)}</p>" +
            $"<p>{refund}</p>");

        return new EmailMessage(to.Email, to.Name, subject, text, html);
    }

    public static string ConfirmedText(OrderConfirmed order) =>
        $"ShopScale: your order {ShortNumber(order.OrderId)} is confirmed. Total {Money(order.TotalCents, order.Currency)}.";

    public static string CancelledText(OrderCancelled order) =>
        $"ShopScale: your order {ShortNumber(order.OrderId)} was cancelled. {order.Reason}";

    /// <summary>The first 8 characters of the id, upper case: enough to recognise an order.</summary>
    public static string ShortNumber(Guid orderId) => orderId.ToString("N")[..8].ToUpperInvariant();

    /// <summary>3000 + "USD" → "30.00 USD". Invariant culture: the same on every server.</summary>
    public static string Money(long cents, string currency) =>
        (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture) + " " + currency;

    private static string Html(string value) => WebUtility.HtmlEncode(value);

    private static string Page(string body) =>
        "<!DOCTYPE html><html><body style=\"font-family:sans-serif\">" + body + "<p>ShopScale</p></body></html>";
}
