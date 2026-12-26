namespace PcControlCenter.Core.Browser;

/// <summary>The small scripts run inside a page. Elements are found again by the number the snapshot gave them.</summary>
internal static class PageScripts
{
    public const string Snapshot = """
        (() => {
          const clean = s => (s || '').replace(/\s+/g, ' ').trim();
          const visible = e => { const r = e.getBoundingClientRect(); const s = getComputedStyle(e);
            return r.width > 1 && r.height > 1 && s.visibility !== 'hidden' && s.display !== 'none' && s.opacity !== '0'; };
          const all = [];
          const walk = root => { for (const e of root.querySelectorAll('*')) { all.push(e); if (e.shadowRoot) walk(e.shadowRoot); } };
          walk(document);
          for (const e of all) e.removeAttribute('data-aurora-id');
          const label = e => clean(e.getAttribute('aria-label') || (e.labels && e.labels[0] && e.labels[0].innerText) || e.placeholder
            || (e.tagName === 'INPUT' && ['submit', 'button', 'reset'].includes(e.type) ? e.value : '')
            || (['INPUT', 'SELECT', 'TEXTAREA'].includes(e.tagName) ? '' : e.innerText) || e.title || e.alt
            || (e.querySelector && e.querySelector('img[alt]') && e.querySelector('img[alt]').alt) || e.name || e.id).slice(0, 80);
          const searchForm = f => {
            if (!f) return false;
            if (f.getAttribute('method') && f.getAttribute('method').toLowerCase() !== 'get') return false;
            const fields = [...f.elements].filter(x => x.tagName === 'TEXTAREA' || (x.tagName === 'INPUT' && !['hidden', 'submit', 'button', 'reset', 'image'].includes(x.type)));
            return fields.length === 1 && (fields[0].type === 'search' || /^(q|query|s|search|k|keyword|search_query)$/i.test(fields[0].name || '') || f.getAttribute('role') === 'search');
          };
          const out = [];
          for (const e of all) {
            const tag = e.tagName, role = e.getAttribute('role'), type = (e.getAttribute('type') || '').toLowerCase();
            let kind = null;
            if (tag === 'A' && e.href) kind = 'link';
            else if (tag === 'BUTTON' || (tag === 'INPUT' && ['submit', 'button', 'image', 'reset'].includes(type)) || role === 'button' || tag === 'SUMMARY') kind = 'button';
            else if (tag === 'INPUT' && ['checkbox', 'radio'].includes(type)) kind = 'check';
            else if (tag === 'SELECT') kind = 'select';
            else if (tag === 'TEXTAREA' || (tag === 'INPUT' && type !== 'hidden' && type !== 'file') || e.isContentEditable && e.getAttribute('contenteditable') !== null) kind = 'field';
            else if (role === 'link' || role === 'tab' || role === 'option' || role === 'menuitem' || e.hasAttribute('onclick')) kind = 'button';
            else if (role === 'checkbox' || role === 'radio' || role === 'switch') kind = 'check';
            if (!kind || e.disabled || !(visible(e) || (kind === 'check' && e.labels && e.labels[0] && visible(e.labels[0])))) continue;
            const item = { id: out.length + 1, kind, name: label(e), type: tag === 'INPUT' ? (e.type || 'text') : '', autocomplete: e.getAttribute('autocomplete') || '' };
            if (kind === 'field') item.value = e.type === 'password' ? (e.value ? '••••' : '') : clean(e.value ?? e.innerText).slice(0, 200);
            if (kind === 'check') item.value = (e.checked || e.getAttribute('aria-checked') === 'true') ? 'sì' : '';
            if (kind === 'select') { item.value = clean(e.selectedOptions[0] && e.selectedOptions[0].text); item.options = [...e.options].slice(0, 20).map(o => clean(o.text)); }
            if (kind === 'link') item.href = e.href;
            const form = e.form || e.closest('form');
            item.submit = !!form && ((tag === 'BUTTON' && (e.getAttribute('type') || 'submit').toLowerCase() === 'submit') || (tag === 'INPUT' && (type === 'submit' || type === 'image')));
            item.search = searchForm(form);
            e.setAttribute('data-aurora-id', item.id);
            out.push(item);
            if (out.length >= 80) break;
          }
          return JSON.stringify({ url: location.href, title: document.title, text: (document.body ? document.body.innerText : '').slice(0, 6000), elements: out });
        })()
        """;

    private const string Find = """
        const find = (root) => { const e = root.querySelector('[data-aurora-id="' + id + '"]'); if (e) return e;
          for (const x of root.querySelectorAll('*')) if (x.shadowRoot) { const f = find(x.shadowRoot); if (f) return f; } return null; };
        const e = find(document); if (!e) return 'gone';
        """;

    public const string Click = "(id) => {" + Find + """
        e.scrollIntoView({ block: 'center' }); if (e.tagName === 'A') e.removeAttribute('target');
        const f = e.form || e.closest('form'); if (f) f.removeAttribute('target'); if (e.removeAttribute) e.removeAttribute('formtarget');
        e.click(); return 'ok'; }
        """;

    public const string Type = "(id, text) => {" + Find + """
        e.scrollIntoView({ block: 'center' }); e.focus();
        if (e.isContentEditable) e.innerText = text;
        else { const proto = e.tagName === 'TEXTAREA' ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
          Object.getOwnPropertyDescriptor(proto, 'value').set.call(e, text); }
        e.dispatchEvent(new Event('input', { bubbles: true })); e.dispatchEvent(new Event('change', { bubbles: true })); return 'ok'; }
        """;

    public const string Choose = "(id, text) => {" + Find + """
        const t = text.trim().toLowerCase();
        const o = [...(e.options || [])].find(o => o.text.trim().toLowerCase() === t) || [...(e.options || [])].find(o => o.text.toLowerCase().includes(t));
        if (!o) return 'none'; e.value = o.value; e.dispatchEvent(new Event('input', { bubbles: true })); e.dispatchEvent(new Event('change', { bubbles: true })); return 'ok'; }
        """;

    public const string Focus = "(id) => {" + Find + " e.focus(); return 'ok'; }";
    public const string Highlight = "(id) => {" + Find + " e.scrollIntoView({ block: 'center' }); e.style.outline = '4px solid #FBBF24'; e.style.outlineOffset = '2px'; return 'ok'; }";
    public const string Unhighlight = "(id) => {" + Find + " e.style.outline = ''; e.style.outlineOffset = ''; return 'ok'; }";
}
