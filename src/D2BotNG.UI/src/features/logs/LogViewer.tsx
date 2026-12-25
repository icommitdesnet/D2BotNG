/**
 * LogViewer component
 *
 * Shows the end of one log file and follows it. Render with `key={file.id}`.
 */

import { useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import { useVirtualizer } from "@tanstack/react-virtual";
import clsx from "clsx";
import { Button, LoadingSpinner } from "@/components/ui";
import type { LogFile } from "@/generated/logfiles_pb";
import { MAX_LOG_LINES, useLogTail } from "@/hooks/useLogFiles";

/** Covers the level tags of Serilog ([ERR]), spdlog ([error]) and kolbot ([Error]). */
const ERROR_LINE = /\[(err|error|ftl|fatal|critical)\]|\berror in\b/i;
const WARNING_LINE = /\[(wrn|warn|warning)\]/i;

function lineClass(line: string): string {
  if (ERROR_LINE.test(line)) return "text-red-400";
  if (WARNING_LINE.test(line)) return "text-orange-400";
  return "text-zinc-300";
}

export function LogViewer({ file }: { file: LogFile }) {
  const [follow, setFollow] = useState(true);
  const [filter, setFilter] = useState("");
  const {
    lines,
    start,
    isLoaded,
    error,
    hasOlder,
    isFull,
    isLoadingOlder,
    loadOlder,
  } = useLogTail(file.id, follow);

  const visible = useMemo(() => {
    const needle = filter.trim().toLowerCase();
    return needle
      ? lines.filter((line) => line.toLowerCase().includes(needle))
      : lines;
  }, [lines, filter]);

  const containerRef = useRef<HTMLDivElement>(null);
  const isAtBottomRef = useRef(true);
  const virtualizer = useVirtualizer({
    count: visible.length,
    getScrollElement: () => containerRef.current,
    estimateSize: () => 20,
    overscan: 40,
  });

  // Stay at the end while new lines arrive, unless the user has scrolled up.
  useEffect(() => {
    if (isAtBottomRef.current && visible.length > 0) {
      virtualizer.scrollToIndex(visible.length - 1, { align: "end" });
    }
  }, [visible, virtualizer]);

  // Older lines are inserted above: keep the line the user was looking at in place.
  const previous = useRef({ start, count: visible.length });
  useLayoutEffect(() => {
    const added = visible.length - previous.current.count;
    if (start < previous.current.start && added > 0) {
      virtualizer.scrollToIndex(added, { align: "start" });
    }
    previous.current = { start, count: visible.length };
  }, [start, visible.length, virtualizer]);

  const handleLoadOlder = () => {
    isAtBottomRef.current = false;
    void loadOlder();
  };

  const handleScroll = () => {
    const el = containerRef.current;
    if (!el) return;
    isAtBottomRef.current =
      el.scrollHeight - el.scrollTop - el.clientHeight < 50;
  };

  return (
    <div className="flex h-full min-h-0 flex-col rounded-lg bg-zinc-900 ring-1 ring-zinc-800">
      <div className="flex flex-wrap items-center gap-2 border-b border-zinc-800 px-3 py-2">
        <span
          className="min-w-0 flex-1 truncate font-mono text-xs text-zinc-300"
          title={file.name}
        >
          {file.name}
        </span>
        <input
          type="text"
          value={filter}
          onChange={(e) => setFilter(e.target.value)}
          placeholder="Filter lines..."
          aria-label="Filter lines"
          className="w-44 rounded border-0 bg-zinc-800 px-2 py-1 text-xs text-zinc-300 ring-1 ring-zinc-700 placeholder:text-zinc-500 focus:ring-d2-gold"
        />
        <label className="flex items-center gap-1.5 text-xs text-zinc-300">
          <input
            type="checkbox"
            checked={follow}
            onChange={(e) => setFollow(e.target.checked)}
            className="rounded border-zinc-600 bg-zinc-800 text-d2-gold focus:ring-d2-gold"
          />
          Follow
        </label>
        <Button
          variant="secondary"
          size="sm"
          onClick={handleLoadOlder}
          disabled={!hasOlder || isFull || isLoadingOlder}
          title={
            isFull
              ? `Showing the maximum of ${MAX_LOG_LINES.toLocaleString()} lines`
              : undefined
          }
        >
          Load older
        </Button>
      </div>

      {error && (
        <div className="border-b border-zinc-800 px-3 py-1.5 text-xs text-red-400">
          {error}
        </div>
      )}

      <div
        ref={containerRef}
        onScroll={handleScroll}
        className="min-h-0 flex-1 overflow-auto bg-zinc-950"
      >
        {!isLoaded ? (
          <LoadingSpinner />
        ) : visible.length === 0 ? (
          <div className="flex h-full items-center justify-center text-sm text-zinc-500">
            {lines.length === 0
              ? "This log is empty."
              : "No loaded line matches the filter."}
          </div>
        ) : (
          <div
            className="relative w-full"
            style={{ height: virtualizer.getTotalSize() }}
          >
            {virtualizer.getVirtualItems().map((item) => (
              <div
                key={item.key}
                data-index={item.index}
                ref={virtualizer.measureElement}
                className={clsx(
                  "absolute left-0 top-0 min-h-5 w-full whitespace-pre-wrap break-all px-3 font-mono text-xs leading-5 hover:bg-zinc-800/50",
                  lineClass(visible[item.index]),
                )}
                style={{ transform: `translateY(${item.start}px)` }}
              >
                {visible[item.index]}
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  );
}
