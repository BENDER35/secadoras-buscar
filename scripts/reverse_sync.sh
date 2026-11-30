#!/usr/bin/env bash
# Sincronizacion inversa GitLab -> GitHub (y aut recuperacion GitHub -> GitLab).
# Se ejecuta dentro de GitLab CI con GH_MIRROR_TOKEN como variable enmascarada.
# Nunca fuerza un push si las dos ramas han divergido: falla y avisa.

set -euo pipefail

GITHUB_REPO="${GITHUB_REPO:-https://github.com/BENDER35/secadoras-buscar.git}"
BRANCH="${BRANCH:-main}"

if [[ -z "${GH_MIRROR_TOKEN:-}" ]]; then
  echo "ERROR: falta la variable GH_MIRROR_TOKEN" >&2
  exit 2
fi

askpass="$(mktemp)"
cat > "$askpass" <<'ASKPASS'
#!/bin/sh
case "$1" in
  *Username*) printf '%s\n' 'x-access-token' ;;
  *) printf '%s\n' "$GH_MIRROR_TOKEN" ;;
esac
ASKPASS
chmod 700 "$askpass"
export GIT_ASKPASS="$askpass"
export GIT_TERMINAL_PROMPT=0
trap 'rm -f "$askpass"' EXIT

git config --global user.name "Mirror Bot"
git config --global user.email "mirror-bot@users.noreply.gitlab.com"

git remote remove github 2>/dev/null || true
git remote add github "$GITHUB_REPO"

echo "Descargando refs de GitLab y GitHub..."
git fetch origin --prune '+refs/heads/*:refs/remotes/origin/*'
git fetch github --prune '+refs/heads/*:refs/remotes/github/*'

if ! git rev-parse --verify "refs/remotes/origin/$BRANCH" >/dev/null; then
  echo "ERROR: no existe origin/$BRANCH" >&2
  exit 2
fi
if ! git rev-parse --verify "refs/remotes/github/$BRANCH" >/dev/null; then
  echo "GitHub no tiene $BRANCH todavia; enviando desde GitLab..."
  git push github "refs/remotes/origin/$BRANCH:refs/heads/$BRANCH"
  exit 0
fi

read -r only_gitlab only_github <<<"$(git rev-list --left-right --count \
  "refs/remotes/origin/$BRANCH...refs/remotes/github/$BRANCH")"
echo "Commits solo en GitLab: $only_gitlab | solo en GitHub: $only_github"

if (( only_gitlab > 0 && only_github > 0 )); then
  echo "ERROR: las ramas han divergido. No se fuerza nada." >&2
  echo "Revisa los commits con: git log --oneline --graph --left-right origin/$BRANCH...github/$BRANCH" >&2
  exit 3
fi

if (( only_gitlab > 0 )); then
  echo "Enviando commits de GitLab a GitHub..."
  git push github "refs/remotes/origin/$BRANCH:refs/heads/$BRANCH"
elif (( only_github > 0 )); then
  echo "GitHub va por delante; recuperando el mirror en GitLab..."
  git push origin "refs/remotes/github/$BRANCH:refs/heads/$BRANCH"
else
  echo "Sincronizados: no hay nada que reenviar."
fi

echo "Sincronizando tags..."
git push github --tags || echo "AVISO: algunos tags no se pudieron enviar (¿conflicto de nombre?)"
echo "Comprobacion final:"
echo "  GitLab $BRANCH = $(git rev-parse refs/remotes/origin/$BRANCH)"
echo "  GitHub $BRANCH = $(git rev-parse refs/remotes/github/$BRANCH)"
