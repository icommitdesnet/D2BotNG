/**
 * Log files on the server: the list, and following one of them.
 *
 * Pulled, unlike most of the app: a log is far too much data to push to every connected client.
 */

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import type { LogChunk } from "@/generated/logfiles_pb";
import { logFileClient } from "@/lib/grpc-client";

const LIST_REFRESH_MS = 10_000;
const FOLLOW_INTERVAL_MS = 2_000;
/** Chunks fetched back to back when a log grows faster than one chunk per interval. */
const MAX_CHUNKS_PER_TICK = 8;
export const MAX_LOG_LINES = 20_000;

export function useLogFiles() {
  return useQuery({
    queryKey: ["logFiles"],
    queryFn: async () => (await logFileClient.listLogFiles({})).files,
    staleTime: 0,
    refetchInterval: LIST_REFRESH_MS,
  });
}

interface LoadedChunk {
  start: bigint;
  end: bigint;
  lines: string[];
}

function toLoaded(chunk: LogChunk): LoadedChunk {
  const lines = chunk.text.split("\n");
  // Chunks hold whole lines, so the text ends in a line break and leaves an empty last element.
  if (lines[lines.length - 1] === "") lines.pop();
  return { start: chunk.startOffset, end: chunk.endOffset, lines };
}

/** Drops the oldest chunks over the line limit, always keeping the newest one. */
function trimOldest(chunks: LoadedChunk[]): LoadedChunk[] {
  let total = chunks.reduce((sum, c) => sum + c.lines.length, 0);
  let first = 0;
  while (total > MAX_LOG_LINES && first < chunks.length - 1) {
    total -= chunks[first].lines.length;
    first++;
  }
  return first > 0 ? chunks.slice(first) : chunks;
}

/**
 * The end of one log file, extended while `follow` is on and the tab is visible.
 *
 * Holds the state of a single file: give the component using it a `key` of the file's id.
 */
export function useLogTail(id: string, follow: boolean) {
  const [chunks, setChunks] = useState<LoadedChunk[]>([]);
  const [partialLine, setPartialLine] = useState("");
  const [isLoaded, setIsLoaded] = useState(false);
  const [isLoadingOlder, setIsLoadingOlder] = useState(false);
  const [error, setError] = useState<string | null>(null);
  /** Where the next read continues; null until the tail has been read. */
  const nextOffset = useRef<bigint | null>(null);

  useEffect(() => {
    let cancelled = false;
    let timer: ReturnType<typeof setTimeout> | undefined;

    const readNew = async () => {
      for (let i = 0; i < MAX_CHUNKS_PER_TICK; i++) {
        const from = nextOffset.current;
        const chunk = await logFileClient.readLogFile({
          id,
          position:
            from === null
              ? { case: undefined }
              : { case: "fromOffset", value: from },
        });
        if (cancelled) return;

        nextOffset.current = chunk.endOffset;
        setPartialLine(chunk.partialLine);
        if (from === null || chunk.reset) {
          setChunks([toLoaded(chunk)]);
        } else if (chunk.text) {
          setChunks((prev) => trimOldest([...prev, toLoaded(chunk)]));
        }
        if (!chunk.text || chunk.endOffset >= chunk.fileSize) return;
      }
    };

    const tick = async () => {
      if (nextOffset.current === null || !document.hidden) {
        try {
          await readNew();
          if (!cancelled) setError(null);
        } catch (err) {
          if (!cancelled) {
            setError(err instanceof Error ? err.message : String(err));
          }
        }
        if (!cancelled) setIsLoaded(true);
      }
      if (!cancelled && follow) timer = setTimeout(tick, FOLLOW_INTERVAL_MS);
    };

    if (follow || nextOffset.current === null) void tick();

    return () => {
      cancelled = true;
      clearTimeout(timer);
    };
  }, [id, follow]);

  const lines = useMemo(() => {
    const all = chunks.flatMap((c) => c.lines);
    return partialLine ? [...all, partialLine] : all;
  }, [chunks, partialLine]);

  const start = chunks[0]?.start ?? 0n;
  const isFull = lines.length >= MAX_LOG_LINES;

  const loadOlder = useCallback(async () => {
    setIsLoadingOlder(true);
    try {
      const chunk = await logFileClient.readLogFile({
        id,
        position: { case: "beforeOffset", value: start },
      });
      // Following may have replaced or trimmed the start meanwhile; then this no longer joins up.
      setChunks((prev) =>
        prev[0]?.start === start ? [toLoaded(chunk), ...prev] : prev,
      );
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setIsLoadingOlder(false);
    }
  }, [id, start]);

  return {
    lines,
    start,
    isLoaded,
    error,
    hasOlder: start > 0n,
    isFull,
    isLoadingOlder,
    loadOlder,
  };
}
