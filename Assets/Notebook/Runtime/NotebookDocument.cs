using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace MapGame.Notebook
{
    // Page pixels live in separate PNGs. This small index only tracks their order
    // and the last page the player had open, without depending on Unity objects.
    public sealed class NotebookDocument
    {
        public const int MaximumPages = 10000;
        private const string StateHeader = "MapGame.Notebook/1";
        private const string StateFileName = "notebook-state.txt";
        private bool opened;

        public string DirectoryPath { get; }
        public int PageIndex { get; private set; }
        public int PageCount { get; private set; } = 1;
        public bool IsOpen => opened;
        public string CurrentPagePath => GetPagePath(PageIndex);
        private string StatePath => Path.Combine(DirectoryPath, StateFileName);

        public NotebookDocument(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("공책 저장 폴더를 지정하세요.", nameof(directory));
            DirectoryPath = Path.GetFullPath(directory);
        }

        public bool TryOpen(out string error)
        {
            error = null;
            try
            {
                int index = 0, count;
                if (File.Exists(StatePath))
                {
                    string[] lines = File.ReadAllLines(StatePath, Encoding.UTF8);
                    if (lines.Length != 3 || lines[0] != StateHeader ||
                        !TryReadNumber(lines[1], "pages=", out count) ||
                        !TryReadNumber(lines[2], "current=", out index) ||
                        count < 1 || count > MaximumPages || index < 0 || index >= count)
                    {
                        error = "공책의 페이지 정보가 손상되었습니다. 저장 폴더의 원본 파일은 유지됩니다.";
                        return false;
                    }
                }
                else
                {
                    // Missing metadata must not hide existing hand-written pages.
                    count = FindExistingPageCount();
                    if (!TryWriteState(index, count, out error)) return false;
                }
                PageIndex = index;
                PageCount = count;
                opened = true;
                return true;
            }
            catch (Exception ex) when (IsStorageError(ex))
            {
                error = "공책을 열 수 없습니다: " + ex.Message;
                return false;
            }
        }

        public bool TryNext(out string error) => TryMoveTo(PageIndex + 1, out error);
        public bool TryPrevious(out string error) => TryMoveTo(PageIndex - 1, out error);

        // Existing pages can be revisited, and only the immediately following
        // page can be appended. Commit metadata before publishing the new state.
        public bool TryMoveTo(int index, out string error)
        {
            if (!RequireOpen(out error)) return false;
            if (index < 0 || index > PageCount || index >= MaximumPages)
            {
                error = index < 0 ? "첫 페이지입니다." : "더 이상 페이지를 넘길 수 없습니다.";
                return false;
            }
            if (index == PageIndex) return true;
            int count = Math.Max(PageCount, index + 1);
            if (!TryWriteState(index, count, out error)) return false;
            PageIndex = index;
            PageCount = count;
            return true;
        }

        public bool TrySave(out string error)
            => RequireOpen(out error) && TryWriteState(PageIndex, PageCount, out error);

        // Also accepts the next unwritten page so the UI can prepare its blank
        // drawing before committing a page turn.
        public string GetPagePath(int index)
        {
            if (index < 0 || index >= MaximumPages) throw new ArgumentOutOfRangeException(nameof(index));
            return Path.Combine(DirectoryPath, "page-" + (index + 1).ToString("D4", CultureInfo.InvariantCulture) + ".png");
        }

        private bool RequireOpen(out string error)
        {
            error = opened ? null : "먼저 공책을 열어 주세요.";
            return opened;
        }

        private int FindExistingPageCount()
        {
            int count = 1;
            if (!Directory.Exists(DirectoryPath)) return count;
            foreach (string file in Directory.EnumerateFiles(DirectoryPath, "page-*.png", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (name.Length <= 5 || !int.TryParse(name.Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                    || number < 1 || number > MaximumPages) continue;
                if (string.Equals(Path.GetFileName(file), Path.GetFileName(GetPagePath(number - 1)), StringComparison.OrdinalIgnoreCase))
                    count = Math.Max(count, number);
            }
            return count;
        }

        private static bool TryReadNumber(string line, string prefix, out int value)
        {
            value = 0;
            return line.StartsWith(prefix, StringComparison.Ordinal) &&
                int.TryParse(line.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        private bool TryWriteState(int index, int count, out string error)
        {
            error = null;
            string temporary = null;
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                temporary = StatePath + ".tmp-" + Guid.NewGuid().ToString("N");
                string state = StateHeader + "\n" +
                    "pages=" + count.ToString(CultureInfo.InvariantCulture) + "\n" +
                    "current=" + index.ToString(CultureInfo.InvariantCulture) + "\n";
                File.WriteAllText(temporary, state, new UTF8Encoding(false));
                if (File.Exists(StatePath)) File.Replace(temporary, StatePath, null);
                else File.Move(temporary, StatePath);
                return true;
            }
            catch (Exception ex) when (IsStorageError(ex))
            {
                error = "공책의 페이지 정보를 저장할 수 없습니다: " + ex.Message;
                return false;
            }
            finally
            {
                if (temporary != null)
                {
                    try { if (File.Exists(temporary)) File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static bool IsStorageError(Exception exception)
            => exception is IOException || exception is UnauthorizedAccessException || exception is System.Security.SecurityException;
    }
}
