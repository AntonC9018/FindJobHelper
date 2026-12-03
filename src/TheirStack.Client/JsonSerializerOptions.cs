
using System.Text.Json.Serialization;

namespace TheirStack;

// The NSwag-generated partial in TheirStackClient.cs declares public virtual
// methods and protected members, so sealing TheirStackClient is a CS0549 error.
#pragma warning disable CR1400
public partial class TheirStackClient
#pragma warning restore CR1400
{
    static partial void UpdateJsonSerializerSettings(System.Text.Json.JsonSerializerOptions settings)
    {
        settings.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault;
        settings.Converters.Add(new EnumMemberConverterFactory());
    }
}
