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
          const referred = e => clean((e.getAttribute('aria-labelledby') || '').split(' ').map(i => { const x = i && document.getElementById(i); return x ? x.innerText || x.textContent : ''; }).join(' '));
          const label = e => clean(e.getAttribute('aria-label') || referred(e) || (e.labels && e.labels[0] && e.labels[0].innerText) || e.placeholder
            || (e.tagName === 'INPUT' && ['submit', 'button', 'reset'].includes(e.type) ? e.value : '')
            || (['INPUT', 'SELECT', 'TEXTAREA'].includes(e.tagName) ? '' : e.innerText) || e.title || e.alt
            || (e.querySelector && e.querySelector('img[alt]') && e.querySelector('img[alt]').alt) || e.name || e.id).slice(0, 80);
          const searchForm = f => {
            if (!f) return false;
            if (f.getAttribute('method') && f.getAttribute('method').toLowerCase() !== 'get') return false;
            const fields = [...f.elements].filter(x => x.tagName === 'TEXTAREA' || (x.tagName === 'INPUT' && !['hidden', 'submit', 'button', 'reset', 'image'].includes(x.type)));
            return fields.length === 1 && (fields[0].type === 'search' || /^(q|query|s|search|k|keyword|search_query)$/i.test(fields[0].name || '') || f.getAttribute('role') === 'search');
          };
          // A shop's results (Amazon's markup): one short line each, to compare them without opening every product.
          const cards = [...document.querySelectorAll('[data-component-type="s-search-result"]')].slice(0, 20);
          const inCard = (c, q) => { const x = c.querySelector(q); return x ? clean(x.getAttribute('aria-label') || x.innerText || x.textContent) : ''; };
          const productName = c => inCard(c, 'h2').slice(0, 60);
          const results = cards.map((c, i) => [i + 1 + '. ' + productName(c), inCard(c, '.a-icon-alt'),
            inCard(c, 'a[href*="customerReviews"]'), inCard(c, '.a-price .a-offscreen'),
            /sponsorizzat|sponsored/i.test(c.innerText) ? 'sponsorizzato' : ''].filter(x => x).join(' | ')).join('\n');
          const found = [], links = new Set();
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
            const item = { kind, name: label(e), type: tag === 'INPUT' ? (e.type || 'text') : '', autocomplete: e.getAttribute('autocomplete') || '' };
            if (kind === 'field') item.value = e.type === 'password' ? (e.value ? '••••' : '') : clean(e.value ?? e.innerText).slice(0, 200);
            if (kind === 'check') item.value = (e.checked || e.getAttribute('aria-checked') === 'true') ? 'sì' : '';
            if (kind === 'select') { item.value = clean(e.selectedOptions[0] && e.selectedOptions[0].text); item.options = [...e.options].slice(0, 20).map(o => clean(o.text)); }
            if (kind === 'link') item.href = e.href;
            const form = e.form || e.closest('form');
            item.submit = !!form && ((tag === 'BUTTON' && (e.getAttribute('type') || 'submit').toLowerCase() === 'submit') || (tag === 'INPUT' && (type === 'submit' || type === 'image')));
            item.search = searchForm(form);
            // Every result has the same cart button: say which product each one is for.
            const card = e.closest('[data-component-type="s-search-result"]');
            if (card && kind === 'button' && productName(card)) item.name = item.name + ' (' + productName(card) + ')';
            // The same address twice (a product's picture and its title) is one link.
            if (kind === 'link') { if (!item.name || links.has(item.href)) continue; links.add(item.href); }
            // A shop's page has hundreds of things to press: the menus at the top must not crowd out "add to cart".
            const rank = kind === 'field' || kind === 'select' || kind === 'check'
              || /carrello|add to (cart|basket)|aggiungi|prosegui|continua|prenota|invia|accedi|accetta|rifiuta/i.test(item.name) ? 0
              : e.closest('header,nav,footer,[role=navigation],[role=banner],[role=contentinfo]') ? 2 : 1;
            found.push({ e, item, rank, at: found.length });
          }
          const out = found.sort((a, b) => a.rank - b.rank || a.at - b.at).slice(0, 60).sort((a, b) => a.at - b.at)
            .map((f, i) => { f.item.id = i + 1; f.e.setAttribute('data-aurora-id', i + 1); return f.item; });
          // The text of the page's own content, when the page says which part that is.
          const main = document.querySelector('main,[role=main],#dp,#search,#centerCol');
          const body = document.body ? document.body.innerText : '';
          const text = main && main.innerText.length > 400 ? main.innerText : body;
          return JSON.stringify({ url: location.href, title: document.title,
            text: (results ? 'Risultati:\n' + results + '\n' : '') + text.slice(0, 6000), elements: out });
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
