# bash completion for pbx (Pbx prebuild engine)
# Install: source this file from ~/.bashrc, or copy to /usr/share/bash-completion/completions/pbx
_pbx_completions() {
    local cur prev
    cur="${COMP_WORDS[COMP_CWORD]}"
    prev="${COMP_WORDS[COMP_CWORD-1]}"

    local verbs="/file /csproj /sln /target /publish /core /clean /tui /dev /strict /validate /schema /migrate /version /help"
    local flags="--file --csproj --sln --target --publish --core --clean --tui --dev --strict --validate --schema --migrate --version --help --quiet --verbose --to -q -v"

    case "$prev" in
        /file|--file|/csproj|--csproj|/sln|--sln|/target|--target)
            COMPREPLY=($(compgen -f -- "$cur"))
            return 0
            ;;
        /publish|--publish)
            COMPREPLY=($(compgen -W "--profile" -- "$cur"))
            return 0
            ;;
        /migrate|--migrate)
            COMPREPLY=($(compgen -f -- "$cur"))
            return 0
            ;;
        /validate|--validate)
            COMPREPLY=($(compgen -f -- "$cur"))
            return 0
            ;;
        /schema|--schema)
            COMPREPLY=($(compgen -W "1.20 1.21" -- "$cur"))
            return 0
            ;;
        /clean|--clean)
            COMPREPLY=($(compgen -W "auto" -- "$cur"))
            return 0
            ;;
    esac

    if [[ "$cur" == -* || "$cur" == /* ]]; then
        COMPREPLY=($(compgen -W "$verbs $flags" -- "$cur"))
    fi
    return 0
}

complete -F _pbx_completions pbx