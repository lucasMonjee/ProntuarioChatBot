/* Formulário de pergunta: mostra o campo de opções só para tipos de escolha. */
(function () {
    var wrapper = document.getElementById('options-field');
    var type = document.querySelector('select[name$="Type"]');
    if (!wrapper || !type) return;
    var withOptions = (wrapper.dataset.optionTypes || '').split(',');
    function sync() { wrapper.hidden = withOptions.indexOf(type.value) === -1; }
    type.addEventListener('change', sync);
    sync();
})();
