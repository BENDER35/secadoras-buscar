# Mirror GitHub ⇄ GitLab

## Arquitectura

```
            push / release / workflow_dispatch
GitHub  ───────────────────────────────────────▶  GitLab
 (canónico)   .github/workflows/mirror-to-gitlab.yml   (mirror)

GitLab  ───────────────────────────────────────▶  GitHub
          pipeline programada/manual
          .gitlab-ci.yml → scripts/reverse_sync.sh
```

- **GitHub es la fuente de verdad.** El workflow envía `refs/heads/main` y los tags a GitLab. No usa `--mirror` para no borrar commits pendientes de reenviar.
- **GitLab → GitHub se hace de forma controlada.** La pipeline se ejecuta cada hora o a mano (`web`, `api` o `schedule`), nunca en cada push del mirror; así no hay bucles.
- `reverse_sync.sh` compara `origin/main` (GitLab) con `github/main`:
  - solo hay commits en GitLab → los envía a GitHub (fast-forward);
  - solo hay commits en GitHub → repara el mirror en GitLab;
  - hay commits en ambos lados → **falla con código 3** y muestra el `git log` de divergencia. Nunca se fuerza un push.

## Secretos

No se guardan tokens en el repositorio.

| Lugar | Nombre | Contenido | Uso |
|---|---|---|---|
| GitHub Actions | `GITLAB_MIRROR_TOKEN` | token de GitLab con `write_repository` | push del mirror |
| GitLab CI | `GH_MIRROR_TOKEN` | token de GitHub con `repo` | sincronización inversa |

Configuración inicial (los valores se leen de las sesiones ya autenticadas de `gh` y `glab`, sin imprimirlos):

```bash
glab config get token --host gitlab.com | gh secret set GITLAB_MIRROR_TOKEN -R BENDER35/secadoras-buscar
gh auth token          | glab variable set GH_MIRROR_TOKEN -m -R BENDER_5000/secadoras-buscar
```

Programación de la sincronización inversa (una vez, con un token de GitLab):

```bash
glab api --method POST projects/BENDER_5000%2Fsecadoras-buscar/pipeline_schedules \
  -f description='Sync inverso horario' -f ref=main -f cron='0 * * * *' -f active=true
```

## Verificación manual

### 1. Comprobar que el mirror está al día

```bash
GH="$(git ls-remote https://github.com/BENDER35/secadoras-buscar.git refs/heads/main | cut -f1)"
GL="$(git ls-remote https://gitlab.com/BENDER_5000/secadoras-buscar.git refs/heads/main | cut -f1)"
echo "GitHub: $GH"
echo "GitLab: $GL"
test "$GH" = "$GL" && echo "OK: mismos commits"
```

### 2. Probar GitHub → GitLab

```bash
echo "$(date -u +%FT%TZ)" > .mirror-test
git add .mirror-test && git commit -m "test: verificar mirror GitHub -> GitLab" && git push origin main
gh run watch "$(gh run list --workflow=mirror-to-gitlab.yml --limit 1 --json databaseId -q '.[0].databaseId')"
# Despues, repetir la comprobacion de hashes del apartado 1.
```

### 3. Probar GitLab → GitHub

```bash
# Commit directo en GitLab mediante API (nunca en GitHub):
glab api --method POST projects/BENDER_5000%2Fsecadoras-buscar/repository/commits \
  -f branch=main -f commit_message='test: verificar mirror GitLab -> GitHub' \
  -f 'actions[][action]=create' -f 'actions[][file_path]=.mirror-test-reverse' \
  -f 'actions[][content]=reverse'

# Lanzar la pipeline inversa:
glab api --method POST projects/BENDER_5000%2Fsecadoras-buscar/pipeline -f ref=main
glab pipeline list -R BENDER_5000/secadoras-buscar

# Verificar que el commit aparece en GitHub:
git fetch origin main && git log origin/main -1 --oneline
```

### 4. Limpieza de los ficheros de prueba

Basta con borrar `.mirror-test` y `.mirror-test-reverse` en GitHub con un commit normal; el workflow los replica en GitLab. Después vuelve a comparar los hashes.

## Si hay divergencia

La pipeline inversa falla y deja de sincronizar para no perder trabajo. Para resolverlo:

```bash
git fetch origin && git fetch github
git log --oneline --graph --left-right origin/main...github/main
# Decide cual lado conservar y aplica el reenvio correspondiente:
git push github origin/main:main        # si GitLab es la fuente correcta
# o bien:
git push origin github/main:main        # si GitHub es la fuente correcta
```

Tras resolver, lanza de nuevo la pipeline o haz un push a `main` en GitHub.

## Release

El ZIP se genera con:

```bash
bash scripts/build_release_zip.sh v0.1.0
gh release create v0.1.0 dist/secadoras-buscar-v0.1.0-win-x64.zip \
  --repo BENDER35/secadoras-buscar --title "v0.1.0" \
  --notes "Buscador secadoras ES/US/UK: exe Windows, script Python y guias ES/EN/bable"
```

El evento `release: published` dispara también el mirror a GitLab.
