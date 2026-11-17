using Microsoft.AspNetCore.Identity;

namespace CertSight.Web.Security;

/// <summary>French messages for the Identity errors the account pages can display.</summary>
internal sealed class FrenchIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError DuplicateEmail(string email) =>
        Error(nameof(DuplicateEmail), "Cette adresse e-mail est déjà utilisée.");

    // The user name is the e-mail address.
    public override IdentityError DuplicateUserName(string userName) =>
        Error(nameof(DuplicateUserName), "Cette adresse e-mail est déjà utilisée.");

    public override IdentityError InvalidEmail(string? email) =>
        Error(nameof(InvalidEmail), "L'adresse e-mail n'est pas valide.");

    public override IdentityError InvalidUserName(string? userName) =>
        Error(nameof(InvalidUserName), "L'adresse e-mail contient des caractères non autorisés.");

    public override IdentityError PasswordTooShort(int length) =>
        Error(nameof(PasswordTooShort), $"Le mot de passe doit contenir au moins {length} caractères.");

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
        Error(nameof(PasswordRequiresUniqueChars), $"Le mot de passe doit contenir au moins {uniqueChars} caractères différents.");

    public override IdentityError PasswordRequiresNonAlphanumeric() =>
        Error(nameof(PasswordRequiresNonAlphanumeric), "Le mot de passe doit contenir au moins un caractère spécial.");

    public override IdentityError PasswordRequiresDigit() =>
        Error(nameof(PasswordRequiresDigit), "Le mot de passe doit contenir au moins un chiffre.");

    public override IdentityError PasswordRequiresLower() =>
        Error(nameof(PasswordRequiresLower), "Le mot de passe doit contenir au moins une minuscule.");

    public override IdentityError PasswordRequiresUpper() =>
        Error(nameof(PasswordRequiresUpper), "Le mot de passe doit contenir au moins une majuscule.");

    public override IdentityError PasswordMismatch() =>
        Error(nameof(PasswordMismatch), "Le mot de passe actuel est incorrect.");

    private static IdentityError Error(string code, string description) => new() { Code = code, Description = description };
}
