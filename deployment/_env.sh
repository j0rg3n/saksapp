# Sourced by the other deployment scripts. Production credentials live outside the repository.
# This is deliberately NOT SAKSAPP_AUTH_DIR: that name is the LOCAL compose stack's credentials
# directory (see .env), and a variable set for local runs must never redirect a deploy.
# Override with SAKSAPP_PROD_AUTH_DIR; the default matches the layout in SPEC.md.
SAKSAPP_PROD_AUTH_DIR="${SAKSAPP_PROD_AUTH_DIR:-$HOME/.config/saksapp/prod}"
if [ ! -r "$SAKSAPP_PROD_AUTH_DIR/secret.env" ]; then
    echo "Missing $SAKSAPP_PROD_AUTH_DIR/secret.env (set SAKSAPP_PROD_AUTH_DIR to override)" >&2
    exit 1
fi
source "$SAKSAPP_PROD_AUTH_DIR/secret.env"
