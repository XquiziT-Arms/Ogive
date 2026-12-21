// Each sheet's side file shows its steps in the Edit history (SideBook names them).
// One line per sheet, so the sheets themselves stay as they were.
using Ogive.Core.Editing;

namespace Ogive.Features.Paper { public sealed partial class PaperViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Bullets { public sealed partial class BulletsViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Downrange { public sealed partial class DownrangeViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Lots { public sealed partial class LotsViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Plan { public sealed partial class PlanViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Explorer { public sealed partial class ExplorerViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Cases { public sealed partial class CasesViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Brass { public sealed partial class BrassViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Manual { public sealed partial class ManualViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Workup { public sealed partial class WorkupViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Rifles { public sealed partial class RiflesViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Batch { public sealed partial class BatchViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Conditions { public sealed partial class ConditionsViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Spreads { public sealed partial class SpreadsViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Spreads { public sealed partial class MeasuredViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Stock { public sealed partial class StockViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.YourData { public sealed partial class YourDataViewModel { internal ISideSteps? EditSteps => _prefs; } }
namespace Ogive.Features.Typo { public sealed partial class TypoViewModel { internal ISideSteps? EditSteps => _book; } }

// Late rounds (41–75), wired at the late merge: their sheets' side files show in the Edit history too, and a sheet whose
// boxes are kept in a draft names the record they were typed for (SelectedId) when it had none of its own.
namespace Ogive.Features.Traces { public sealed partial class TracesViewModel { internal ISideSteps? EditSteps => _book; public string SelectedId => (CurrentLoad()?.Path ?? "") + "|" + _selected; } }
namespace Ogive.Features.GroupStats { public sealed partial class GroupStatsViewModel { internal ISideSteps? EditSteps => _book; public string SelectedId => CurrentLoad()?.Path ?? ""; } }
namespace Ogive.Features.Equipment { public sealed partial class EquipmentViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Find { public sealed partial class FindViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Handguns { public sealed partial class HandgunsViewModel { internal ISideSteps? EditSteps => _book; public string SelectedId => _selected; } }
namespace Ogive.Features.Checklists { public sealed partial class ChecklistsViewModel { internal ISideSteps? EditSteps => _book; public string SelectedId => _list; } }
namespace Ogive.Features.Optics { public sealed partial class OpticsViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Suppressor { public sealed partial class SuppressorViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Match { public sealed partial class MatchViewModel { internal ISideSteps? EditSteps => _book; } }
namespace Ogive.Features.Cast
{
    public sealed partial class CastViewModel
    {
        internal ISideSteps? EditSteps => _book;

        /// <summary>A step of the alloy log alone, from the Edit history (the sheet's own Undo may take a bullet-lot step
        /// first; those show under Bullets).</summary>
        internal void StepLog(bool undo)
        {
            if (_book == null) return;
            Commit();
            var (from, to) = undo ? (_undoIn, _redoIn) : (_redoIn, _undoIn);
            Exception? problem;
            bool done = undo ? _book.Undo(out problem) : _book.Redo(out problem);
            if (done)
            {
                int at = from.LastIndexOf(false);
                if (at >= 0) from.RemoveAt(at);
                to.Add(false);
            }
            else if (problem != null) SayProblem?.Invoke(Ogive.Core.Loc.T("Cast.NotWritten"), problem);
            Reload();
        }
    }
}
namespace Ogive.Features.Weather
{
    public sealed partial class WeatherViewModel
    {
        internal ISideSteps? EditSteps => _conds;
        internal ISideSteps? LogSteps => _logs;
        public string SelectedId => _selected;

        /// <summary>A step of one of the two files (string conditions or weather logs), from the Edit history, whichever
        /// tab the sheet shows.</summary>
        internal void StepIn(bool conds, bool undo)
        {
            if (!Commit()) return;
            Exception? problem = null;
            bool done = conds
                ? (undo ? _conds?.Undo(out problem) : _conds?.Redo(out problem)) == true
                : (undo ? _logs?.Undo(out problem) : _logs?.Redo(out problem)) == true;
            if (!done && problem != null) SayProblem?.Invoke(Ogive.Core.Loc.T("Weather.NotWritten"), problem);
            Reload();
        }
    }
}
