import { flexRender, getCoreRowModel, useReactTable, type ColumnDef } from '@tanstack/react-table';
import { useVirtualizer } from '@tanstack/react-virtual';
import { useRef } from 'react';
import { cn } from '../lib/cn';

export interface DataTableProps<TRow> {
  /** The accessible name of the table (a caption a screen reader says). */
  caption: string;
  columns: ColumnDef<TRow>[];
  data: TRow[];
  getRowId: (row: TRow) => string;
  /** The height of the visible area, in px: only the rows in it are in the DOM (09 §1: low-end first). */
  height?: number;
  rowHeight?: number;
  selectedId?: string | null;
  onSelect?: (row: TRow) => void;
  /**
   * Whether the first column names each row (`th scope="row"`) and stays in view while the table scrolls sideways (09 UX-111: "tabla virtualizada con
   * primera columna fija"): a person or a group, with the figures of its row to the right. The frame then takes the focus, named by the caption, so the
   * keyboard scrolls a table wider than the page (WCAG 2.1.1).
   */
  rowHeader?: boolean;
}

/**
 * A table of many rows, virtualized (09 §2.1: TanStack Table; 05 §15.2: "tabla de datos con virtualización"): the header stays, and only the visible
 * rows are rendered, with padding rows that keep the scroll. A row is selected with the pointer, Enter or Space, and the selected one says so
 * (aria-current: a table is not a grid, where aria-selected would belong). With `rowHeader`, the first column names its row and stays fixed on the left.
 */
export function DataTable<TRow>({
  caption,
  columns,
  data,
  getRowId,
  height = 480,
  rowHeight = 48,
  selectedId,
  onSelect,
  rowHeader = false,
}: DataTableProps<TRow>) {
  // TanStack Table hands back functions whose identity changes on every render, which the React Compiler cannot memoize. The web does not use the
  // compiler, so the table is used as its documentation says.
  // eslint-disable-next-line react-hooks/incompatible-library
  const table = useReactTable({ columns, data, getCoreRowModel: getCoreRowModel(), getRowId });
  const scroller = useRef<HTMLDivElement>(null);
  const rows = table.getRowModel().rows;
  const virtualizer = useVirtualizer({
    count: rows.length,
    getScrollElement: () => scroller.current,
    estimateSize: () => rowHeight,
    overscan: 8,
    initialRect: { width: 0, height },
  });
  const items = virtualizer.getVirtualItems();
  const before = items[0]?.start ?? 0;
  const after = virtualizer.getTotalSize() - (items.at(-1)?.end ?? 0);

  return (
    <div
      aria-label={rowHeader ? caption : undefined}
      className={cn(
        'overflow-auto rounded-card border border-border',
        rowHeader &&
          'focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring',
      )}
      ref={scroller}
      role={rowHeader ? 'region' : undefined}
      style={{ maxHeight: height }}
      // A frame that scrolls sideways is reached with the keyboard to scroll it (axe scrollable-region-focusable), when its rows have nothing to focus.
      tabIndex={rowHeader ? 0 : undefined}
    >
      <table aria-rowcount={rows.length + 1} className="w-full border-collapse text-body-dense">
        <caption className="sr-only">{caption}</caption>
        {/* Above the fixed first column of the rows, which scrolls under it. */}
        <thead className={cn('sticky top-0 bg-muted', rowHeader && 'z-20')}>
          {table.getHeaderGroups().map((group) => (
            <tr aria-rowindex={1} key={group.id}>
              {group.headers.map((header, index) => (
                <th
                  className={cn(
                    'px-3 py-2 text-left font-semibold',
                    rowHeader && index === 0 && 'sticky left-0 z-10 bg-muted',
                  )}
                  key={header.id}
                  scope="col"
                >
                  {flexRender(header.column.columnDef.header, header.getContext())}
                </th>
              ))}
            </tr>
          ))}
        </thead>
        <tbody>
          {before > 0 && (
            <tr aria-hidden="true">
              <td style={{ height: before }} />
            </tr>
          )}
          {items.map((item) => {
            const row = rows[item.index];
            if (row === undefined) {
              return null;
            }

            const selected = row.id === selectedId;
            return (
              <tr
                aria-rowindex={item.index + 2}
                aria-current={selected ? 'true' : undefined}
                className={cn(
                  'group border-t border-border',
                  onSelect && 'cursor-pointer hover:bg-accent',
                  selected && 'bg-accent',
                )}
                key={row.id}
                onClick={
                  onSelect
                    ? () => {
                        onSelect(row.original);
                      }
                    : undefined
                }
                onKeyDown={
                  onSelect
                    ? (event) => {
                        if (event.key === 'Enter' || event.key === ' ') {
                          event.preventDefault();
                          onSelect(row.original);
                        }
                      }
                    : undefined
                }
                style={{ height: rowHeight }}
                tabIndex={onSelect ? 0 : undefined}
              >
                {row.getVisibleCells().map((cell, index) =>
                  rowHeader && index === 0 ? (
                    // Opaque, so the cells that scroll sideways pass under it; it takes the color of its row when selected or under the pointer.
                    <th
                      className={cn(
                        'sticky left-0 z-10 px-3 py-2 text-left font-normal',
                        selected ? 'bg-accent' : 'bg-background',
                        onSelect && 'group-hover:bg-accent',
                      )}
                      key={cell.id}
                      scope="row"
                    >
                      {flexRender(cell.column.columnDef.cell, cell.getContext())}
                    </th>
                  ) : (
                    <td className="px-3 py-2" key={cell.id}>
                      {flexRender(cell.column.columnDef.cell, cell.getContext())}
                    </td>
                  ),
                )}
              </tr>
            );
          })}
          {after > 0 && (
            <tr aria-hidden="true">
              <td style={{ height: after }} />
            </tr>
          )}
        </tbody>
      </table>
    </div>
  );
}
