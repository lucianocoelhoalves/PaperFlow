using System.Text.RegularExpressions;

namespace PaperFlow.Validators;

public sealed class ValidationErrors : Dictionary<string, List<string>>
{
    public bool HasErrors => Count > 0;

    public void AddError(string field, string message)
    {
        if (!TryGetValue(field, out var messages))
        {
            messages = new List<string>();
            Add(field, messages);
        }

        if (!messages.Contains(message))
        {
            messages.Add(message);
        }
    }

    public IDictionary<string, string[]> ToDictionary() => this.ToDictionary(
        entry => entry.Key,
        entry => entry.Value.ToArray());
}

public abstract class ValidatorBase
{
    protected static void Required(string value, string field, string message, ValidationErrors errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.AddError(field, message);
        }
    }

    protected static void MaxLength(string value, int maxLength, string field, string message, ValidationErrors errors)
    {
        if (!string.IsNullOrWhiteSpace(value) && value.Trim().Length > maxLength)
        {
            errors.AddError(field, message);
        }
    }

    protected static void Matches(string value, string pattern, string field, string message, ValidationErrors errors)
    {
        if (!string.IsNullOrWhiteSpace(value) && !Regex.IsMatch(value, pattern))
        {
            errors.AddError(field, message);
        }
    }

    protected static void MinValue(int value, int minimum, string field, string message, ValidationErrors errors)
    {
        if (value < minimum)
        {
            errors.AddError(field, message);
        }
    }

    protected static void MinValue(double value, double minimum, string field, string message, ValidationErrors errors)
    {
        if (value < minimum)
        {
            errors.AddError(field, message);
        }
    }

    protected static void MaiorQue(double value, double minimo, string field, string message, ValidationErrors errors)
    {
        if (value <= minimo)
        {
            errors.AddError(field, message);
        }
    }
}
