/** Text a spreadsheet would run as a formula, unless it is just a number. */
const FORMULA = /^[=+\-@\t\r][^]/;
const NUMBER = /^-?[\d.,]+%?$/;

/**
 * One value as a CSV field: always quoted, so commas, quotes and line breaks survive, and with an
 * apostrophe in front of text that a spreadsheet would otherwise run as a formula. The server's exports
 * do the same.
 */
export function csvCell(value: string | number | null | undefined): string {
  const text = String(value ?? '');
  const safe = typeof value === 'string' && FORMULA.test(text) && !NUMBER.test(text) ? `'${text}` : text;
  return `"${safe.replace(/"/g, '""')}"`;
}
