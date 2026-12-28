/* Configuração da IA: vincula o campo de modelo à lista de modelos encontrados no servidor. */
(function () {
    var model = document.querySelector('input[name="Model"]');
    if (model && document.getElementById('models')) model.setAttribute('list', 'models');
})();
