import { ChangeDetectionStrategy, Component, ElementRef, ViewEncapsulation, computed, effect, input, model, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MERGE_FIELDS } from './marketing-models';

const PLAIN = new Set(['p', 'br', 'b', 'strong', 'i', 'em', 'u', 'ul', 'ol', 'li', 'h2', 'h3', 'blockquote']);
const DROPPED = new Set(['script', 'style', 'iframe', 'object', 'embed', 'svg', 'math', 'head', 'title', 'template', 'noscript', 'textarea', 'select', 'button', 'input']);
const FIELD_LABEL = new Map(MERGE_FIELDS.map((field) => [field.key.toLowerCase(), field.label]));
const FIELD_PATTERN = /\{\{\s*([A-Za-z]+)\s*\}\}/g;

function escapeText(text: string): string {
  return text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
}

function escapeAttribute(text: string): string {
  return escapeText(text).replace(/"/g, '&quot;');
}

/** A web or mail address the email may link to; anything else (javascript:, data:) is refused. */
export function safeUrl(value: string | null | undefined, mailto = true): string | null {
  const url = (value ?? '').trim();
  if (!url || url.length > 2000) {
    return null;
  }

  try {
    const parsed = new URL(url);
    return parsed.protocol === 'https:' || parsed.protocol === 'http:' || (mailto && parsed.protocol === 'mailto:') ? url : null;
  } catch {
    return null;
  }
}

function chip(field: string): string {
  const label = FIELD_LABEL.get(field.toLowerCase()) ?? field;
  return `<span class="mk-field" data-field="${escapeAttribute(field)}" contenteditable="false">${escapeText(label)}</span>`;
}

/**
 * Rebuilds HTML from the parts an email may hold, the same parts the server keeps: paragraphs, bold,
 * italic, underline, lists, headings, links (class "btn" for a button) and images. For the editor,
 * `{{Field}}` turns into a chip; for storing, chips turn back into `{{Field}}`.
 */
export function rebuildEmail(html: string, forEditor: boolean): string {
  const doc = new DOMParser().parseFromString(`<body>${html ?? ''}</body>`, 'text/html');
  return walk(doc.body, forEditor).replace(/^(<br>)+|(<br>)+$/g, '').trim();
}

function walk(parent: Node, forEditor: boolean): string {
  let out = '';
  parent.childNodes.forEach((node) => {
    if (node.nodeType === Node.TEXT_NODE) {
      // The zero-width space after a chip only lets the cursor step past it; it never reaches the email.
      const text = escapeText((node.textContent ?? '').replace(/\u200B/g, ''));
      out += forEditor ? text.replace(FIELD_PATTERN, (_, field: string) => chip(field)) : text;
      return;
    }

    if (node.nodeType !== Node.ELEMENT_NODE) {
      return;
    }

    const element = node as HTMLElement;
    const tag = element.tagName.toLowerCase();
    if (DROPPED.has(tag)) {
      return;
    }

    if (element.dataset['field']) {
      out += forEditor ? chip(element.dataset['field']) : `{{${element.dataset['field']}}}`;
      return;
    }

    const inner = walk(element, forEditor);
    if (tag === 'br') {
      out += '<br>';
    } else if (tag === 'div') {
      // Browsers make a new line a <div>; an email keeps paragraphs.
      out += inner ? `<p>${inner}</p>` : '<p><br></p>';
    } else if (PLAIN.has(tag)) {
      out += `<${tag}>${inner}</${tag}>`;
    } else if (tag === 'a') {
      const href = safeUrl(element.getAttribute('href'));
      const button = element.classList.contains('btn') ? ' class="btn"' : '';
      out += href ? `<a href="${escapeAttribute(href)}"${button}>${inner}</a>` : inner;
    } else if (tag === 'img') {
      const src = safeUrl(element.getAttribute('src'), false);
      out += src ? `<img src="${escapeAttribute(src)}" alt="${escapeAttribute(element.getAttribute('alt') ?? '')}">` : '';
    } else {
      out += inner;
    }
  });
  return out;
}

/** Example details the preview fills in, and how a missing one reads in the real email. */
export interface SamplePerson { readonly firstName?: string | null; readonly lastName?: string | null; readonly company?: string | null; readonly city?: string | null; readonly email?: string | null }

export function fillFields(text: string, person: SamplePerson, senderName: string | null | undefined, html: boolean): string {
  return (text ?? '').replace(FIELD_PATTERN, (match, field: string) => {
    const value: string | null = ({
      firstname: person.firstName || 'there',
      lastname: person.lastName || '',
      fullname: [person.firstName, person.lastName].filter(Boolean).join(' ') || 'there',
      company: person.company || 'your company',
      city: person.city || 'your city',
      email: person.email || '',
      sendername: senderName || '',
    } as Record<string, string>)[field.toLowerCase()] ?? null;
    return value === null ? match : html ? escapeText(value) : value;
  });
}

/** True when the email has words in it, not only empty paragraphs. */
export function hasText(html: string | null | undefined): boolean {
  return !!html && (new DOMParser().parseFromString(`<body>${html}</body>`, 'text/html').body.textContent?.trim().length ?? 0) > 0;
}

type Insert = 'link' | 'button' | 'image' | null;

/** Writing an email like a normal email: bold, lists, links, a button, an image, and the person's details as chips. */
@Component({
  selector: 'gggs-crm-email-editor',
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  template: `
    <div class="mk-editor">
      <div class="mk-tools" role="toolbar" aria-label="Format the email">
        <button type="button" (mousedown)="$event.preventDefault()" (click)="run('bold')" title="Bold" aria-label="Bold"><b>B</b></button>
        <button type="button" (mousedown)="$event.preventDefault()" (click)="run('italic')" title="Italic" aria-label="Italic"><i>I</i></button>
        <button type="button" (mousedown)="$event.preventDefault()" (click)="run('underline')" title="Underline" aria-label="Underline"><u>U</u></button>
        <button type="button" (mousedown)="$event.preventDefault()" (click)="heading()" title="Heading" aria-label="Heading">H</button>
        <span class="mk-sep"></span>
        <button type="button" (mousedown)="$event.preventDefault()" (click)="run('insertUnorderedList')"><i class="pi pi-list" aria-hidden="true"></i> List</button>
        <button type="button" (mousedown)="$event.preventDefault()" (click)="open('link')"><i class="pi pi-link" aria-hidden="true"></i> Link</button>
        <button type="button" (mousedown)="$event.preventDefault()" (click)="open('button')"><i class="pi pi-stop" aria-hidden="true"></i> Button</button>
        <button type="button" (mousedown)="$event.preventDefault()" (click)="open('image')"><i class="pi pi-image" aria-hidden="true"></i> Image</button>
      </div>
      @if (inserting(); as kind) {
        <div class="mk-insert">
          @if (kind === 'button') {
            <input type="text" [(ngModel)]="label" placeholder="Button words, such as Book a call" aria-label="Button words" />
          }
          <input type="url" [(ngModel)]="url" [placeholder]="kind === 'image' ? 'https://… address of the picture' : 'https://… where it goes'" aria-label="Address" (keydown.enter)="insert()" />
          <button type="button" class="btn btn--sm btn--primary" (click)="insert()">Add</button>
          <button type="button" class="btn btn--sm" (click)="inserting.set(null)">Cancel</button>
          @if (insertError()) {
            <span class="mk-insert-error">{{ insertError() }}</span>
          }
        </div>
      }
      <div #area class="mk-area" contenteditable="true" role="textbox" aria-multiline="true" aria-label="The email" (input)="changed()" (blur)="changed()" (keyup)="remember()" (mouseup)="remember()"></div>
      <div class="mk-fields"><span>Insert:</span>
        @for (field of fields; track field.key) {
          <button type="button" (mousedown)="$event.preventDefault()" (click)="insertField(field.key)">{{ field.label }}</button>
        }
      </div>
    </div>
  `,
})
export class EmailEditor {
  /** The email as stored: safe HTML with `{{Field}}` placeholders. */
  readonly value = model('');
  protected readonly fields = MERGE_FIELDS;
  protected readonly inserting = signal<Insert>(null);
  protected readonly insertError = signal<string | null>(null);
  protected url = '';
  protected label = '';
  private readonly area = viewChild.required<ElementRef<HTMLDivElement>>('area');
  private emitted: string | null = null;
  private range: Range | null = null;

  constructor() {
    effect(() => {
      const value = this.value();
      const element = this.area().nativeElement;
      if (value !== this.emitted) {
        element.innerHTML = rebuildEmail(value, true);
        this.emitted = value;
      }
    });
  }

  protected run(command: string): void {
    this.area().nativeElement.focus();
    document.execCommand(command);
    this.changed();
  }

  protected heading(): void {
    this.area().nativeElement.focus();
    document.execCommand('formatBlock', false, 'h2');
    this.changed();
  }

  protected open(kind: Exclude<Insert, null>): void {
    this.remember();
    this.url = '';
    this.label = '';
    this.insertError.set(null);
    this.inserting.set(kind);
  }

  protected insert(): void {
    const kind = this.inserting();
    const url = safeUrl(this.url, kind !== 'image');
    if (!url) {
      this.insertError.set('Give a full address starting with https://');
      return;
    }

    const href = escapeAttribute(url);
    const selected = this.range && !this.range.collapsed;
    this.restore();
    if (kind === 'image') {
      document.execCommand('insertHTML', false, `<img src="${href}" alt="">`);
    } else if (kind === 'button') {
      document.execCommand('insertHTML', false, `<a href="${href}" class="btn">${escapeText(this.label.trim() || 'Find out more')}</a>&nbsp;`);
    } else if (selected) {
      document.execCommand('createLink', false, url);
    } else {
      document.execCommand('insertHTML', false, `<a href="${href}">${escapeText(url)}</a>&nbsp;`);
    }

    this.inserting.set(null);
    this.changed();
  }

  protected insertField(key: string): void {
    this.restore();
    document.execCommand('insertHTML', false, `${chip(key)}\u200B`);
    this.changed();
  }

  protected remember(): void {
    const selection = window.getSelection();
    if (selection && selection.rangeCount > 0 && this.area().nativeElement.contains(selection.anchorNode)) {
      this.range = selection.getRangeAt(0).cloneRange();
    }
  }

  protected changed(): void {
    const html = rebuildEmail(this.area().nativeElement.innerHTML, false);
    if (html !== this.emitted) {
      this.emitted = html;
      this.value.set(html);
    }
  }

  private restore(): void {
    const element = this.area().nativeElement;
    element.focus();
    const selection = window.getSelection();
    if (this.range && selection) {
      selection.removeAllRanges();
      selection.addRange(this.range);
    } else if (selection) {
      selection.selectAllChildren(element);
      selection.collapseToEnd();
    }
  }
}

/** The email as a person will see it in their inbox, with the footer every email gets. */
@Component({
  selector: 'gggs-crm-email-preview',
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  template: `
    <div class="mk-mail">
      <div class="mk-mail-head">
        <b>{{ fromName() || 'Your organisation' }}</b>{{ fromAddress() ? ' · ' + fromAddress() : '' }}
        <span class="mk-mail-subject">{{ subjectShown() || '(no subject yet)' }}</span>
        @if (previewShown()) {
          <span class="mk-mail-pre">{{ previewShown() }}</span>
        }
      </div>
      <div class="mk-mail-body" [innerHTML]="bodyShown()"></div>
      <div class="mk-mail-foot">{{ footer() }}<br><u>Unsubscribe</u> · added to every email</div>
    </div>
  `,
})
export class EmailPreview {
  readonly subject = input<string | null | undefined>('');
  readonly previewText = input<string | null | undefined>('');
  readonly body = input<string | null | undefined>('');
  readonly person = input<SamplePerson>({});
  readonly fromName = input<string | null | undefined>(null);
  readonly fromAddress = input<string | null | undefined>(null);
  readonly footer = input<string | null | undefined>('');
  protected readonly subjectShown = computed(() => fillFields(this.subject() ?? '', this.person(), this.fromName(), false));
  protected readonly previewShown = computed(() => fillFields(this.previewText() ?? '', this.person(), this.fromName(), false));
  protected readonly bodyShown = computed(() => fillFields(rebuildEmail(this.body() ?? '', false), this.person(), this.fromName(), true) || '<p class="mk-mail-empty">Nothing written yet.</p>');
}
