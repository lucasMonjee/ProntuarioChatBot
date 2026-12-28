/* Tour do sistema: abre no primeiro acesso de cada usuário e no botão "Ajuda".
   No painel, mostra o sistema todo; nas outras telas, explica a tela aberta.
   Os passos são os elementos com data-tour; o servidor só desenha os que a pessoa pode usar. */
(function () {
    'use strict';

    var opener = document.getElementById('tour-open');
    if (!opener) return;

    var app = document.getElementById('app');
    var content = document.getElementById('content');
    var layer, hole, card, steps, index, previousFocus;

    function make(tag, cls, text) {
        var n = document.createElement(tag);
        if (cls) n.className = cls;
        if (text) n.textContent = text;
        return n;
    }

    function start(whole) {
        if (layer) return;
        var help = content.dataset.help;
        if (help && !whole) {
            steps = [{ title: 'O que é esta tela?', text: help }].concat(stepsIn(content));
            steps.push({ el: opener, title: 'Pronto!', text: 'Se tiver dúvida de novo, clique neste botão. Quer rever o que tem no menu?', more: true });
        } else {
            steps = [{ title: 'Boas-vindas!', text: 'Vou mostrar onde fica cada coisa. Leia com calma e clique em Próximo. Nada aqui muda os seus dados.' }]
                .concat(stepsIn(document.getElementById('sidebar')), help ? [] : stepsIn(content), stepsIn(opener.parentElement));
        }
        index = 0;
        previousFocus = document.activeElement;

        layer = make('div', 'tour');
        hole = make('div', 'tour-hole');
        card = make('div', 'tour-card');
        card.setAttribute('role', 'dialog');
        card.setAttribute('aria-modal', 'true');
        card.setAttribute('aria-labelledby', 'tour-title');
        layer.appendChild(hole); layer.appendChild(card);
        document.body.appendChild(layer);
        document.addEventListener('keydown', onKey);
        window.addEventListener('resize', place);
        show();
    }

    function stepsIn(root) {
        return Array.prototype.map.call(root.querySelectorAll('[data-tour]'), function (el) {
            return { el: el, title: el.dataset.tourTitle, text: el.dataset.tour };
        });
    }

    function show() {
        var step = steps[index], last = index === steps.length - 1;
        card.textContent = '';
        card.appendChild(make('div', 'tour-count', (index + 1) + ' de ' + steps.length));
        var title = make('h2', '', step.title); title.id = 'tour-title';
        card.appendChild(title);
        card.appendChild(make('p', '', step.text));

        var actions = make('div', 'tour-actions');
        if (!last) actions.appendChild(button('Fechar', 'btn btn-ghost tour-skip', stop));
        if (step.more) actions.appendChild(button('Ver o menu', 'btn btn-ghost tour-skip', function () { stop(); start(true); }));
        if (index > 0) actions.appendChild(button('Voltar', 'btn btn-secondary', function () { index--; show(); }));
        var next = button(last ? 'Entendi' : 'Próximo', 'btn btn-primary', function () { if (last) stop(); else { index++; show(); } });
        actions.appendChild(next);
        card.appendChild(actions);

        // No celular o menu fica escondido: abre só enquanto o passo aponta para ele.
        var inMenu = !!(step.el && step.el.closest('.sidebar'));
        app.classList.toggle('sidebar-open', inMenu);
        app.classList.toggle('tour-still', true); // sem animação, para medir a posição certa
        if (step.el) step.el.scrollIntoView({ block: 'center' });
        place();
        next.focus();
    }

    function button(text, cls, action) {
        var b = make('button', cls, text);
        b.type = 'button';
        b.addEventListener('click', action);
        return b;
    }

    function place() {
        var step = steps[index], gap = 14, w = window.innerWidth, h = window.innerHeight;
        hole.classList.toggle('tour-hole-empty', !step.el);
        if (!step.el) {
            hole.style.cssText = '';
            card.style.left = Math.max(12, (w - card.offsetWidth) / 2) + 'px';
            card.style.top = Math.max(12, (h - card.offsetHeight) / 2) + 'px';
            return;
        }
        var r = step.el.getBoundingClientRect(), pad = 5;
        hole.style.left = (r.left - pad) + 'px'; hole.style.top = (r.top - pad) + 'px';
        hole.style.width = (r.width + 2 * pad) + 'px'; hole.style.height = (r.height + 2 * pad) + 'px';

        var beside = r.right + gap + card.offsetWidth < w - 12;
        var left = beside ? r.right + gap : r.right - card.offsetWidth;
        var top = beside ? r.top - pad : r.bottom + gap;
        if (!beside && top + card.offsetHeight > h - 12) top = r.top - gap - card.offsetHeight;
        card.style.left = Math.min(Math.max(12, left), Math.max(12, w - card.offsetWidth - 12)) + 'px';
        card.style.top = Math.min(Math.max(12, top), Math.max(12, h - card.offsetHeight - 12)) + 'px';
    }

    function onKey(e) {
        if (e.key === 'Escape') { stop(); return; }
        if (e.key !== 'Tab') return;
        var all = card.querySelectorAll('button'), first = all[0], last = all[all.length - 1];
        if (!card.contains(document.activeElement) || (!e.shiftKey && document.activeElement === last)) { e.preventDefault(); first.focus(); }
        else if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
    }

    function stop() {
        layer.remove(); layer = null;
        app.classList.remove('sidebar-open', 'tour-still');
        document.removeEventListener('keydown', onKey);
        window.removeEventListener('resize', place);
        if (previousFocus && previousFocus.focus) previousFocus.focus();
        if (opener.dataset.auto !== '1') return;
        opener.dataset.auto = '0';
        fetch(opener.dataset.seenUrl, { method: 'POST', headers: { 'RequestVerificationToken': window.App.antiforgery(), 'X-Requested-With': 'XMLHttpRequest' } })
            .catch(function () { /* sem conexão: o tour volta no próximo acesso */ });
    }

    opener.addEventListener('click', function () { start(false); });
    if (opener.dataset.auto === '1') start(true);
})();
