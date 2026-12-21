using CheatSheet.Core.Models;

namespace CheatSheet.Core.Interfaces;

public interface ISettingsStore
{
    AppSettings Load();
    void Save(AppSettings settings);
}
