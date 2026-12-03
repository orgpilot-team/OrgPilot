proxy_pass http://127.0.0.1:8081;
proxy_set_header Host __HOST__;
proxy_set_header X-Forwarded-Proto https;
proxy_set_header X-Forwarded-Host __HOST__;
proxy_set_header X-Forwarded-Port 443;
proxy_set_header X-Forwarded-For "";
proxy_set_header Forwarded "";
proxy_redirect off;
