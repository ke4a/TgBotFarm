using BotFarm.Core.Payments;

namespace BotFarm.Core.UnitTests.Payments;

[TestFixture]
public class PaymentCallbacksTests
{
    [TestCase(123456789L, 50, "123456789:50")]
    [TestCase(1L, 1, "1:1")]
    public void BuildRefundData_DonorAndAmount_JoinsThemWithColon(long donorId, int amount, string expected)
    {
        Assert.That(PaymentCallbacks.BuildRefundData(donorId, amount), Is.EqualTo(expected));
    }

    [Test]
    public void BuildRefundData_LargestValues_FitsCallbackDataWithLongestKey()
    {
        var data = $"{PaymentCallbacks.RefundConfirm}:{PaymentCallbacks.BuildRefundData(long.MaxValue, PaymentLimits.MaxDonationStars)}";

        Assert.That(System.Text.Encoding.UTF8.GetByteCount(data), Is.LessThanOrEqualTo(64));
    }

    [TestCase(123456789L, 50)]
    [TestCase(1L, 10000)]
    [TestCase(long.MaxValue, int.MaxValue)]
    public void TryParseRefundData_BuiltData_ReturnsTheSameValues(long donorId, int amount)
    {
        var parsed = PaymentCallbacks.TryParseRefundData(
            PaymentCallbacks.BuildRefundData(donorId, amount), out var parsedDonor, out var parsedAmount);

        Assert.Multiple(() =>
        {
            Assert.That(parsed, Is.True);
            Assert.That(parsedDonor, Is.EqualTo(donorId));
            Assert.That(parsedAmount, Is.EqualTo(amount));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("123")]
    [TestCase("123:")]
    [TestCase(":50")]
    [TestCase("abc:50")]
    [TestCase("123:abc")]
    [TestCase("123:5.5")]
    [TestCase("123:-5")]
    [TestCase("-123:50")]
    [TestCase("123:50:7")]
    [TestCase("123: 50")]
    [TestCase("123:99999999999")]
    public void TryParseRefundData_MalformedData_ReturnsFalse(string? data)
    {
        Assert.That(PaymentCallbacks.TryParseRefundData(data, out _, out _), Is.False);
    }

    [TestCase(-1001234567890L, "donation:-1001234567890")]
    [TestCase(42L, "donation:42")]
    public void BuildDonationPayload_ChatId_PrefixesTheId(long chatId, string expected)
    {
        Assert.That(PaymentCallbacks.BuildDonationPayload(chatId), Is.EqualTo(expected));
    }

    [TestCase(-1001234567890L)]
    [TestCase(42L)]
    [TestCase(long.MinValue)]
    public void TryParseDonationPayload_BuiltPayload_ReturnsTheSameChat(long chatId)
    {
        var parsed = PaymentCallbacks.TryParseDonationPayload(PaymentCallbacks.BuildDonationPayload(chatId), out var parsedChat);

        Assert.Multiple(() =>
        {
            Assert.That(parsed, Is.True);
            Assert.That(parsedChat, Is.EqualTo(chatId));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("donation:")]
    [TestCase("donation:abc")]
    [TestCase("donation:12:34")]
    [TestCase("donation: 42")]
    [TestCase("Donation:42")]
    [TestCase("42")]
    [TestCase("other:42")]
    public void TryParseDonationPayload_NotADonationPayload_ReturnsFalse(string? payload)
    {
        Assert.That(PaymentCallbacks.TryParseDonationPayload(payload, out _), Is.False);
    }
}
