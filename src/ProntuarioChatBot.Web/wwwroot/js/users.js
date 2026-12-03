/* Formulário de usuário: ao trocar o perfil, sugere as permissões padrão dele. */
(function () {
    var list = document.getElementById('permission-list');
    var role = document.getElementById('Role');
    if (!list || !role) return;
    var defaults = JSON.parse(list.dataset.roleDefaults || '{}');
    role.addEventListener('change', function () {
        var wanted = defaults[role.value] || [];
        list.querySelectorAll('input[type="checkbox"]').forEach(function (cb) { cb.checked = wanted.indexOf(cb.value) !== -1; });
    });
})();
