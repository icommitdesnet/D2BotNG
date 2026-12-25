/**
 * LogsPage component
 *
 * Lists the manager's and the engine's log files, and shows the selected one.
 * The profile filter and the selected file live in the URL, so a view can be linked to.
 */

import { useMemo } from "react";
import { useSearchParams } from "react-router-dom";
import clsx from "clsx";
import { timestampDate } from "@bufbuild/protobuf/wkt";
import { DocumentTextIcon } from "@heroicons/react/24/outline";
import { EmptyState, LoadingSpinner, Select } from "@/components/ui";
import { LogFileKind, type LogFile } from "@/generated/logfiles_pb";
import { useLogFiles } from "@/hooks/useLogFiles";
import { formatDateTimeParts } from "@/lib/format";
import { useProfiles, useSettings } from "@/stores/event-store";
import { LogViewer } from "./LogViewer";

const MANAGER_GROUP = "Manager";
const UNASSIGNED_GROUP = "No profile";

function groupOf(file: LogFile): string {
  if (file.kind === LogFileKind.MANAGER) return MANAGER_GROUP;
  return file.profile || UNASSIGNED_GROUP;
}

function formatSize(bytes: bigint): string {
  const size = Number(bytes);
  if (size < 1024) return `${size} B`;
  if (size < 1024 * 1024) return `${(size / 1024).toFixed(1)} KB`;
  return `${(size / 1024 / 1024).toFixed(1)} MB`;
}

export function LogsPage() {
  const [searchParams, setSearchParams] = useSearchParams();
  const profileFilter = searchParams.get("profile") ?? "";
  const selectedId = searchParams.get("file") ?? "";

  const { data: files, error, isPending } = useLogFiles();
  const profiles = useProfiles();
  const settings = useSettings();

  const shown = useMemo(
    () =>
      (files ?? []).filter(
        (f) => !profileFilter || f.profile === profileFilter,
      ),
    [files, profileFilter],
  );

  // Manager first, profiles by name, files that match no profile last. Within a group the
  // server's order stays: newest first.
  const groups = useMemo(() => {
    const byName = new Map<string, LogFile[]>();
    for (const file of shown) {
      const name = groupOf(file);
      byName.set(name, [...(byName.get(name) ?? []), file]);
    }
    const rank = (files: LogFile[]) =>
      files[0].kind === LogFileKind.MANAGER ? 0 : files[0].profile ? 1 : 2;
    return [...byName].sort(
      ([a, aFiles], [b, bFiles]) =>
        rank(aFiles) - rank(bFiles) || a.localeCompare(b),
    );
  }, [shown]);

  // What the scripts say is of most interest. Right after a crash the newest file is a packet
  // dump; the log leading up to it says more.
  const firstGroup = groups[0]?.[1] ?? [];
  const selected =
    shown.find((f) => f.id === selectedId) ??
    firstGroup.find((f) => f.kind === LogFileKind.SCRIPT) ??
    firstGroup.find((f) => f.kind !== LogFileKind.CRASH) ??
    firstGroup[0] ??
    null;

  const profileOptions = [
    { value: "", label: "All logs" },
    ...profiles.map((p) => ({ value: p.profile.name, label: p.profile.name })),
  ];

  const selectProfile = (profile: string) =>
    setSearchParams(profile ? { profile } : {}, { replace: true });

  const selectFile = (file: LogFile) =>
    setSearchParams(
      profileFilter
        ? { profile: profileFilter, file: file.id }
        : { file: file.id },
      { replace: true },
    );

  if (isPending) return <LoadingSpinner fullPage />;

  return (
    <div className="flex h-[calc(100dvh-5rem)] min-h-[30rem] flex-col gap-4 lg:h-[calc(100dvh-4rem)]">
      <div className="-mx-4 border-b border-zinc-800/50 px-4 pb-3 pt-4 sm:-mx-6 sm:px-6 lg:-mx-8 lg:px-8">
        <div className="flex items-center justify-between gap-3">
          <h1 className="text-lg font-bold text-zinc-100">Logs</h1>
          <div className="w-56">
            <Select
              aria-label="Profile"
              options={profileOptions}
              value={profileFilter}
              onChange={(e) => selectProfile(e.target.value)}
            />
          </div>
        </div>
        {settings && !settings.server?.password && (
          <p className="mt-2 text-xs text-zinc-500">
            Logs can contain game names and passwords. No server password is
            set, so anyone who can reach this page can read them.
          </p>
        )}
      </div>

      {error && (
        <p className="text-sm text-red-400">
          Could not load the list of logs: {error.message}
        </p>
      )}

      {!selected ? (
        !error && (
          <EmptyState
            icon={DocumentTextIcon}
            title="No logs found"
            description={
              profileFilter
                ? `There are no log files for ${profileFilter} yet. They appear once its game has been started.`
                : "Log files appear here once a game has been started."
            }
          />
        )
      ) : (
        <div className="flex min-h-0 flex-1 flex-col gap-4 lg:flex-row">
          <nav
            aria-label="Log files"
            className="max-h-40 shrink-0 overflow-y-auto rounded-lg bg-zinc-900 p-2 ring-1 ring-zinc-800 lg:max-h-none lg:w-72"
          >
            {groups.map(([name, groupFiles]) => (
              <div key={name} className="mb-3 last:mb-0">
                <h2 className="truncate px-2 py-1 text-xs font-semibold text-d2-gold">
                  {name}
                </h2>
                {groupFiles.map((file) => (
                  <LogFileButton
                    key={file.id}
                    file={file}
                    isSelected={file.id === selected.id}
                    onSelect={selectFile}
                  />
                ))}
              </div>
            ))}
          </nav>
          <div className="min-h-0 min-w-0 flex-1">
            <LogViewer key={selected.id} file={selected} />
          </div>
        </div>
      )}
    </div>
  );
}

function LogFileButton({
  file,
  isSelected,
  onSelect,
}: {
  file: LogFile;
  isSelected: boolean;
  onSelect: (file: LogFile) => void;
}) {
  const modified = file.modified
    ? formatDateTimeParts(timestampDate(file.modified))
    : null;

  return (
    <button
      type="button"
      onClick={() => onSelect(file)}
      aria-current={isSelected}
      title={file.framework ? `${file.name} (${file.framework})` : file.name}
      className={clsx(
        "block w-full rounded px-2 py-1.5 text-left",
        isSelected ? "bg-zinc-800" : "hover:bg-zinc-800/50",
      )}
    >
      <span
        className={clsx(
          "block truncate text-xs",
          file.kind === LogFileKind.CRASH ? "text-red-400" : "text-zinc-200",
        )}
      >
        {file.name}
      </span>
      <span className="block text-xs text-zinc-500">
        {modified && `${modified.date} ${modified.time} · `}
        {formatSize(file.size)}
      </span>
    </button>
  );
}
