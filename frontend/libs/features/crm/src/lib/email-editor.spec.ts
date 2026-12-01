import { fillFields, hasText, rebuildEmail, safeUrl } from './email-editor';

describe('email editor', () => {
  it('keeps only the parts an email may hold, dropping scripts, handlers and unsafe links', () => {
    const html = '<p onclick="x()">Hi <b>there</b><script>alert(1)</script></p><a href="javascript:alert(1)">bad</a><a href="https://gggs.example/offer" class="btn big">Book</a><img src="data:x" alt="">';
    expect(rebuildEmail(html, false)).toBe('<p>Hi <b>there</b></p>bad<a href="https://gggs.example/offer" class="btn">Book</a>');
  });

  it('turns a browser line into a paragraph', () => {
    expect(rebuildEmail('First<div>Second</div>', false)).toBe('First<p>Second</p>');
  });

  it('shows merge fields as chips while editing and stores them as placeholders', () => {
    const forEditor = rebuildEmail('<p>Hi {{FirstName}},</p>', true);
    expect(forEditor).toContain('data-field="FirstName"');
    expect(forEditor).toContain('>First name</span>');
    expect(rebuildEmail(forEditor, false)).toBe('<p>Hi {{FirstName}},</p>');
    // What the editor leaves after a chip so the cursor can step past it is not stored.
    expect(rebuildEmail('<p>Hi <span data-field="FirstName">First name</span>\u200B, there</p>', false)).toBe('<p>Hi {{FirstName}}, there</p>');
  });

  it('fills in a person, with friendly words for what is missing, encoded for HTML', () => {
    expect(fillFields('Hi {{FirstName}} at {{Company}}', { firstName: 'Ananya' }, null, false)).toBe('Hi Ananya at your company');
    expect(fillFields('{{Company}}', { company: 'A & <B>' }, null, true)).toBe('A &amp; &lt;B&gt;');
    expect(fillFields('{{Unknown}}', {}, null, false)).toBe('{{Unknown}}');
  });

  it('accepts web and mail addresses only', () => {
    expect(safeUrl('https://gggs.example')).toBe('https://gggs.example');
    expect(safeUrl('mailto:a@b.example')).toBe('mailto:a@b.example');
    expect(safeUrl('mailto:a@b.example', false)).toBeNull();
    expect(safeUrl('javascript:alert(1)')).toBeNull();
    expect(safeUrl('gggs.example')).toBeNull();
  });

  it('knows an empty email from one with words', () => {
    expect(hasText('<p><br></p>')).toBe(false);
    expect(hasText('<p>Hello</p>')).toBe(true);
  });
});
