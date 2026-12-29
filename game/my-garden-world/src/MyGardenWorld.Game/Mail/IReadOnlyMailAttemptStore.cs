using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Game.Mail;

/// <summary>Read-only consumer-owned port for the mail attempt ledger. Exposes only the read operation
/// used by read-only preflight evaluation; it carries no write or lease capability and no file path.</summary>
public interface IReadOnlyMailAttemptStore
{
    MailAttemptFileRead Read();
}
