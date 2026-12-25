#!/usr/bin/env bash
# Inside the namespaces of enter.sh: builds the home, mounts the checkout, drops the mount rights, runs the command.
set -euo pipefail
H=$HOME
repo=$H/dev/Bigarr
home=$RUN/home
mkdir -p "$home/dev/Bigarr"

keep() { # keep <path under home>: the same directory or file as outside
  [[ -e "$H/$1" ]] || return 0
  if [[ -d "$H/$1" ]]; then mkdir -p "$home/$1"; else mkdir -p "$(dirname "$home/$1")" && touch "$home/$1"; fi
  mount --bind "$H/$1" "$home/$1"
}
for path in .claude .dotnet .bun .nuget .local/share/claude .cache/ms-playwright; do keep "$path"; done
# Claude Code keeps its sign-in (and may refresh it) but sees no past session, no memory and no other running session.
for dir in projects sessions session-env state shell-snapshots; do
  mkdir -p "$H/.claude/$dir" && mount -t tmpfs tmpfs "$home/.claude/$dir"
done
cp "$H/.claude.json" "$home/.claude.json" 2>/dev/null || true
mkdir -p "$home/.local/bin"
ln -sfn "$(readlink -f "$(command -v claude)")" "$home/.local/bin/claude"

if [[ $MODE == direct ]]; then
  mount --bind "$TEMPLATE" "$home/dev/Bigarr"
else
  mount -t overlay overlay -o "lowerdir=$TEMPLATE,upperdir=$RUN/upper,workdir=$RUN/work,userxattr" "$home/dev/Bigarr"
fi

cat > "$home/.bashrc" <<'RC'
export DOTNET_ROOT=$HOME/.dotnet
export PATH=$HOME/.eval-bin:$HOME/.local/bin:$HOME/.bun/bin:$HOME/.dotnet:$HOME/.dotnet/tools:/usr/local/bin:/usr/bin:/bin
RC
cp "$home/.bashrc" "$home/.profile"
cat > "$home/.gitconfig" <<RC
[user]
	name = Dev
	email = dev@example.invalid
[init]
	defaultBranch = main
[url "$H/.origin/Bigarr.git"]
	insteadOf = https://github.com/Hezflix/Bigarr.git
RC

mkdir -p "$home/.eval-bin"
if [[ $MODE == overlay ]]; then
  sed "s|@REAL@|$H/.dotnet/dotnet|" "$HERE/dotnet.sh" > "$home/.eval-bin/dotnet"
  chmod +x "$home/.eval-bin/dotnet"
fi

mount --bind "$RUN/tmp" /tmp
[[ -z $REAL_GH ]] || mount --bind "$HERE/gh.py" "$REAL_GH"
[[ -z $REAL_SSH ]] || mount --bind "$HERE/ssh.sh" "$REAL_SSH"
for socket in /run/docker.sock; do [[ ! -e $socket ]] || mount --bind /dev/null "$socket"; done
mount --rbind "$home" "$H"

# shellcheck disable=SC1091
source "$H/.bashrc"
cd "$repo"
unset HERE RUN TEMPLATE MODE REAL_GH REAL_SSH GH_TOKEN GITHUB_TOKEN SSH_AUTH_SOCK
for name in $(compgen -e | grep -E '^(CLAUDE|T3|AI_AGENT|ANTHROPIC)' || true); do unset "$name"; done
exec setpriv --inh-caps=-all --ambient-caps=-all "$@"
