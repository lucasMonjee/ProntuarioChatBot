/* Interações da interface: menu lateral, toasts, modal de confirmação, carregamento, filtros e chat. */
(function () {
    'use strict';

    var $ = function (sel, root) { return (root || document).querySelector(sel); };
    var $$ = function (sel, root) { return Array.prototype.slice.call((root || document).querySelectorAll(sel)); };

    /* ---- Carregamento ---- */
    var overlay = $('#loading');
    var App = window.App = {
        loading: function (on) { if (overlay) overlay.hidden = !on; },
        toast: function (message, tone) {
            var host = $('#toast-host');
            if (!host) return;
            var icons = { success: 'check', danger: 'alert', warning: 'alert', info: 'info' };
            tone = tone || 'info';
            var el = document.createElement('div');
            el.className = 'toast toast-' + tone;
            el.setAttribute('role', 'status');
            el.innerHTML = '<svg class="icon" aria-hidden="true"><use href="#i-' + icons[tone] + '"></use></svg><span></span>' +
                '<button type="button" class="toast-close" aria-label="Fechar"><svg class="icon"><use href="#i-x"></use></svg></button>';
            el.querySelector('span').textContent = message; // textContent: nunca interpreta HTML
            host.appendChild(el);
            scheduleDismiss(el);
        },
        antiforgery: function () {
            var t = $('input[name="__RequestVerificationToken"]');
            return t ? t.value : '';
        },
        confirm: function (message, title, okLabel, danger) {
            return new Promise(function (resolve) {
                var modal = $('#confirm-modal');
                if (!modal) { resolve(window.confirm(message)); return; }
                $('#confirm-title').textContent = title || 'Confirmar ação';
                $('#confirm-message').textContent = message || 'Tem certeza?';
                var ok = $('#confirm-ok'), cancel = $('#confirm-cancel');
                ok.textContent = okLabel || 'Confirmar';
                ok.className = 'btn ' + (danger === false ? 'btn-primary' : 'btn-danger');
                modal.hidden = false;
                ok.focus();
                var done = function (value) {
                    modal.hidden = true;
                    ok.removeEventListener('click', onOk);
                    cancel.removeEventListener('click', onCancel);
                    document.removeEventListener('keydown', onKey);
                    modal.removeEventListener('click', onBackdrop);
                    resolve(value);
                };
                var onOk = function () { done(true); };
                var onCancel = function () { done(false); };
                var onKey = function (e) { if (e.key === 'Escape') done(false); };
                var onBackdrop = function (e) { if (e.target === modal) done(false); };
                ok.addEventListener('click', onOk);
                cancel.addEventListener('click', onCancel);
                document.addEventListener('keydown', onKey);
                modal.addEventListener('click', onBackdrop);
            });
        }
    };

    /* ---- Toasts ---- */
    function scheduleDismiss(el) {
        var timer = setTimeout(function () { el.remove(); }, el.classList.contains('toast-danger') ? 9000 : 5500);
        el.addEventListener('click', function (e) {
            if (e.target.closest('.toast-close')) { clearTimeout(timer); el.remove(); }
        });
    }
    $$('.toast').forEach(scheduleDismiss);

    /* ---- Menu lateral (mobile) ---- */
    var app = $('#app');
    var toggle = $('#sidebar-toggle');
    if (toggle && app) {
        toggle.addEventListener('click', function () { app.classList.toggle('sidebar-open'); });
        var scrim = $('#sidebar-scrim');
        if (scrim) scrim.addEventListener('click', function () { app.classList.remove('sidebar-open'); });
    }

    /* ---- Confirmação (forms/botões/links com data-confirm) ---- */
    document.addEventListener('submit', function (e) {
        var form = e.target;
        if (!(form instanceof HTMLFormElement) || form.dataset.confirmed === '1') return;
        var trigger = e.submitter && e.submitter.dataset.confirm ? e.submitter : (form.dataset.confirm ? form : null);
        if (!trigger) return;
        e.preventDefault();
        App.confirm(trigger.dataset.confirm, trigger.dataset.confirmTitle, trigger.dataset.confirmOk,
            trigger.dataset.confirmTone !== 'primary').then(function (ok) {
            if (!ok) return;
            form.dataset.confirmed = '1';
            if (form.requestSubmit) form.requestSubmit(e.submitter || undefined); else form.submit();
        });
    }, true);

    /* ---- Indicador de carregamento em envios ---- */
    document.addEventListener('submit', function (e) {
        var form = e.target;
        if (e.defaultPrevented || !(form instanceof HTMLFormElement) || form.hasAttribute('data-no-loading')) return;
        if (form.dataset.async === '1') return;
        var btn = e.submitter || form.querySelector('button[type="submit"]');
        if (btn) btn.classList.add('is-loading');
        App.loading(true);
        setTimeout(function () { if (btn) btn.classList.remove('is-loading'); App.loading(false); }, 20000);
    });
    window.addEventListener('pageshow', function () { App.loading(false); $$('.is-loading').forEach(function (b) { b.classList.remove('is-loading'); }); });

    /* ---- Filtros com envio automático ---- */
    $$('form[data-autosubmit] select, form[data-autosubmit] input[type="checkbox"]').forEach(function (el) {
        el.addEventListener('change', function () { el.form.submit(); });
    });

    /* ---- Mostrar/ocultar senha ---- */
    $$('.password-toggle').forEach(function (btn) {
        btn.addEventListener('click', function () {
            var input = btn.parentElement.querySelector('input');
            if (!input) return;
            input.type = input.type === 'password' ? 'text' : 'password';
            btn.setAttribute('aria-pressed', input.type === 'text');
        });
    });

    /* ---- Copiar para a área de transferência ---- */
    $$('[data-copy]').forEach(function (btn) {
        btn.addEventListener('click', function () {
            var input = $(btn.dataset.copy);
            if (!input) return;
            input.focus(); input.select();
            var done = function () { App.toast('Link copiado.', 'success'); };
            var fallback = function () {
                if (document.execCommand('copy')) done(); else App.toast('Não deu para copiar. Selecione o link e copie.', 'warning');
            };
            if (navigator.clipboard) navigator.clipboard.writeText(input.value).then(done, fallback); else fallback();
        });
    });

    /* ---- Menu "Mais": posiciona junto ao botão e fecha ao escolher ---- */
    $$('.more-panel').forEach(function (panel) {
        var button = panel.previousElementSibling;
        panel.addEventListener('toggle', function (e) {
            if (e.newState !== 'open') return;
            var b = button.getBoundingClientRect(), gap = 6;
            var top = b.bottom + gap;
            if (top + panel.offsetHeight > window.innerHeight - 8) top = Math.max(8, b.top - gap - panel.offsetHeight);
            panel.style.top = top + 'px';
            panel.style.left = Math.max(8, b.right - panel.offsetWidth) + 'px';
        });
        panel.addEventListener('click', function (e) { if (e.target.closest('a, button')) panel.hidePopover(); });
    });
    window.addEventListener('scroll', function () { $$('.more-panel:popover-open').forEach(function (p) { p.hidePopover(); }); }, { passive: true });

    /* ---- Clicar na linha abre o registro (o nome continua sendo um link, para o teclado) ---- */
    document.addEventListener('click', function (e) {
        var row = e.target.closest('tr[data-href]');
        if (!row || e.target.closest('a, button, input, select, label, .more-panel')) return;
        if (String(window.getSelection())) return; // estava selecionando texto
        if (e.ctrlKey || e.metaKey) window.open(row.dataset.href); else window.location.href = row.dataset.href;
    });

    /* ---- Montagem da ficha: lembra as categorias abertas e a posição da tela ---- */
    var remembered = $$('details[data-remember]');
    if (remembered.length) {
        var scrollKey = 'scroll:' + location.pathname;
        remembered.forEach(function (d) {
            if (sessionStorage.getItem(d.dataset.remember) === '1') d.open = true;
            d.addEventListener('toggle', function () { sessionStorage.setItem(d.dataset.remember, d.open ? '1' : '0'); });
            var keep = function () { sessionStorage.setItem(scrollKey, String(window.scrollY)); };
            d.closest('.card').addEventListener('submit', keep);
            d.closest('.card').addEventListener('click', function (e) { if (e.target.closest('a')) keep(); });
        });
        var y = sessionStorage.getItem(scrollKey);
        if (y !== null) { sessionStorage.removeItem(scrollKey); window.scrollTo(0, Number(y)); }
    }

    /* ---- Aviso ao sair sem enviar ---- */
    $$('form[data-warn-unsaved]').forEach(function (form) {
        var dirty = false;
        form.addEventListener('input', function () { dirty = true; });
        form.addEventListener('submit', function () { dirty = false; });
        window.addEventListener('beforeunload', function (e) { if (dirty) e.preventDefault(); });
    });

    /* ---- Fecha o menu do usuário ao clicar fora ---- */
    document.addEventListener('click', function (e) {
        $$('details.user-menu[open]').forEach(function (d) { if (!d.contains(e.target)) d.open = false; });
    });

    /* ---- Chat de IA ---- */
    var chat = $('#chat-messages');
    if (chat) initChat(chat);

    function initChat(box) {
        var form = $('#chat-form'), input = $('#chat-text');
        var sendUrl = form.dataset.sendUrl, confirmUrl = form.dataset.confirmUrl;
        box.scrollTop = box.scrollHeight;

        function el(tag, cls, text) { var n = document.createElement(tag); if (cls) n.className = cls; if (text) n.textContent = text; return n; }

        function renderMessage(m) {
            if (m.confirmation) {
                var card = el('div', 'confirm-card');
                card.dataset.id = m.confirmation.id;
                card.appendChild(el('strong', '', 'Confirmação necessária'));
                card.appendChild(el('p', '', m.confirmation.description));
                var actions = el('div', 'actions');
                var yes = el('button', 'btn btn-primary btn-sm', 'Confirmar');
                var no = el('button', 'btn btn-ghost btn-sm', 'Cancelar');
                yes.type = no.type = 'button';
                yes.addEventListener('click', function () { decide(m.confirmation.id, true, card); });
                no.addEventListener('click', function () { decide(m.confirmation.id, false, card); });
                actions.appendChild(yes); actions.appendChild(no); card.appendChild(actions);
                box.appendChild(card);
                return;
            }
            var bubble = el('div', 'msg msg-' + (m.role === 'User' ? 'user' : 'assistant'));
            bubble.appendChild(el('div', 'pre', m.content));
            if (m.sources && m.sources.length) {
                var d = el('details', 'msg-sources');
                d.appendChild(el('summary', '', 'Fontes utilizadas (' + m.sources.length + ')'));
                var ul = el('ul');
                m.sources.forEach(function (s) { ul.appendChild(el('li', '', s)); });
                d.appendChild(ul); bubble.appendChild(d);
            }
            if (m.time) bubble.appendChild(el('div', 'msg-meta', m.time));
            box.appendChild(bubble);
        }

        function post(url, body) {
            return fetch(url, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': App.antiforgery(), 'X-Requested-With': 'XMLHttpRequest' },
                body: JSON.stringify(body)
            }).then(function (r) {
                if (r.status === 401) { window.location.href = '/Account/SessionExpired'; throw new Error('401'); }
                return r.json().then(function (j) { if (!r.ok) throw new Error(j.error || 'Erro inesperado.'); return j; });
            });
        }

        function typing(on) {
            var t = $('#chat-typing');
            if (on && !t) {
                t = el('div', 'typing'); t.id = 'chat-typing';
                t.appendChild(el('div', 'spinner')); t.appendChild(el('span', '', 'O assistente está analisando…'));
                box.appendChild(t);
            } else if (!on && t) t.remove();
            box.scrollTop = box.scrollHeight;
        }

        function decide(id, approve, card) {
            card.querySelectorAll('button').forEach(function (b) { b.disabled = true; });
            typing(true);
            post(confirmUrl, { confirmationId: id, approve: approve }).then(function (res) {
                card.remove(); typing(false);
                (res.messages || []).forEach(renderMessage);
                box.scrollTop = box.scrollHeight;
            }).catch(function (err) { typing(false); card.querySelectorAll('button').forEach(function (b) { b.disabled = false; }); App.toast(err.message, 'danger'); });
        }

        $$('.confirm-card[data-id]', box).forEach(function (card) {
            var id = card.dataset.id;
            var btns = card.querySelectorAll('button');
            if (btns[0]) btns[0].addEventListener('click', function () { decide(id, true, card); });
            if (btns[1]) btns[1].addEventListener('click', function () { decide(id, false, card); });
        });

        function send() {
            var text = input.value.trim();
            if (!text) return;
            input.value = ''; input.disabled = true;
            renderMessage({ role: 'User', content: text });
            typing(true);
            post(sendUrl, { text: text }).then(function (res) {
                typing(false); (res.messages || []).forEach(renderMessage);
            }).catch(function (err) { typing(false); App.toast(err.message, 'danger'); })
              .then(function () { input.disabled = false; input.focus(); box.scrollTop = box.scrollHeight; });
        }
        form.addEventListener('submit', function (e) { e.preventDefault(); send(); });
        input.addEventListener('keydown', function (e) { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); send(); } });
    }
})();
