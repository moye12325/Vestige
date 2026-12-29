using System.IO;
using static Vestige.Library.KeptRawFiles;

namespace Vestige.Library;

internal sealed partial class CardImportPlan
{
    // Only inspect names in the pinned output directory. No RAW decoding or EXIF guessing.
    private sealed class PairChecks(CardImportPlan plan, CancellationToken token)
    {
        private readonly Dictionary<string, Source> input = plan.sources.ToDictionary(
            s => s.Photo.RelativePath, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Source> checkedFiles = new(StringComparer.OrdinalIgnoreCase);

        public void Remember(Source file) => checkedFiles[file.Photo.RelativePath] = file;

        public void Check(string target, bool allowVerification = false)
        {
            string extension = Path.GetExtension(target);
            bool jpeg = RawFileAssociations.IsJpeg(extension);
            if (!jpeg && !RawFormats.Supports(extension)) return;
            string stem = Path.GetFileNameWithoutExtension(target);
            var directory = new DirectoryInfo(Path.GetDirectoryName(target)!);
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = false, AttributesToSkip = 0, MatchCasing = MatchCasing.CaseInsensitive
            };
            foreach (var other in directory.EnumerateFiles(stem + ".*", options))
            {
                token.ThrowIfCancellationRequested();
                if (!(jpeg ? RawFormats.Supports(other.Extension) : RawFileAssociations.IsJpeg(other.Extension)) ||
                    !stem.Equals(Path.GetFileNameWithoutExtension(other.Name), StringComparison.OrdinalIgnoreCase)) continue;
                string relative = Path.GetRelativePath(plan.Destination, other.FullName);
                if (!input.TryGetValue(relative, out var expected))
                    throw new CardImportConflict(Ui.Format($"目标有源清单以外的同主名照片，可能造成错误配对。请选择独立目录。{relative}"));
                var current = Snapshot(plan.Destination, other.FullName);
                // Windows enumeration preserves the on-disk case. The path used to open it may differ.
                if (checkedFiles.TryGetValue(relative, out var previous) && current.Id == previous.Id &&
                    current.Changed == previous.Changed && current.Photo.Length == previous.Photo.Length &&
                    current.Photo.ModifiedTicks == previous.Photo.ModifiedTicks) continue;
                // A retry can encounter an existing half before its normal turn in the sorted list.
                if (!allowVerification || current.Id == expected.Id)
                    throw new CardImportConflict(Ui.Format($"同组文件已改变或尚未核对，请重新核对。{relative}"));
                using var source = OpenVerified(plan.Root, expected);
                using var destination = OpenVerified(plan.Destination, current);
                if (!CardImportTransfer.Compare(source, destination, false, _ => { }, token))
                    throw new CardImportConflict(Ui.Format($"同组文件与源卡内容不同，不混合两次拍摄。{relative}"));
                Remember(current);
            }
        }
    }
}
