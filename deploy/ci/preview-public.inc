# Explicit browser routes. No public admin, health, OpenAPI, Replay or database access.
location ^~ /api/account/ {
    include /preview/backend.inc;
}
location = /signin-oidc {
    include /preview/backend.inc;
}
location = /signout-callback-oidc {
    include /preview/backend.inc;
}
location ^~ /realms/orgpilot/ {
    include /preview/identity.inc;
}
location = /realms/orgpilot {
    include /preview/identity.inc;
}
location ^~ /resources/ {
    include /preview/identity.inc;
}
location ~ ^/(admin|internal|openapi|health|api|realms|signout-oidc)(/|$) {
    return 404;
}
location / {
    proxy_set_header Host __HOST__;
    proxy_set_header X-Forwarded-Proto https;
    proxy_set_header X-Forwarded-For "";
    proxy_set_header Forwarded "";
    proxy_pass http://127.0.0.1:5081;
}
