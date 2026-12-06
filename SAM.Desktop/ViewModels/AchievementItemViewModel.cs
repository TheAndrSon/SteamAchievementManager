using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using SAM.Core.Models;

namespace SAM.Desktop.ViewModels;

public partial class AchievementItemViewModel : ObservableObject
{
    public AchievementItemViewModel(
        uint appId,
        AchievementDefinition definition,
        AchievementState? state)
    {
        AppId = appId;
        Definition = definition;
        _isAchieved = state?.IsAchieved ?? false;
        UnlockTime = state?.UnlockTime;
    }

    public uint AppId { get; }
    public AchievementDefinition Definition { get; }
    public string Id => Definition.Id;
    public string Name => Definition.Name;
    public string Description => Definition.Description;
    public bool IsProtected => Definition.IsProtected;
    public bool IsHidden => Definition.IsHidden;
    public DateTimeOffset? UnlockTime { get; }

    [ObservableProperty]
    private bool _isAchieved;

    [ObservableProperty]
    private bool _isSelected;

    public string UnlockTimeText => UnlockTime is null
        ? ""
        : UnlockTime.Value.ToString("dd MMM yyyy, HH:mm", CultureInfo.CurrentCulture);

    public string AchievedText => IsAchieved
        ? App.GetString("Game.Achieved")
        : App.GetString("Game.NotAchieved");

    public string IconUrl
    {
        get
        {
            string? value = IsAchieved ? Definition.IconNormal : Definition.IconLocked;
            if (string.IsNullOrWhiteSpace(value))
            {
                value = Definition.IconNormal;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                return "";
            }

            if (value.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }

            string file = Path.HasExtension(value) ? value : value + ".jpg";
            return $"https://cdn.steamstatic.com/steamcommunity/public/images/apps/{AppId}/{file}";
        }
    }

    partial void OnIsAchievedChanged(bool value)
    {
        OnPropertyChanged(nameof(IconUrl));
        OnPropertyChanged(nameof(AchievedText));
    }
}
