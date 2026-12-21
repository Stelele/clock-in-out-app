/// <summary>
/// The API vhost. Without TLS it only answers the ACME challenge, so it passes <c>nginx -t</c>
/// before a certificate exists; with TLS it proxies to the loopback-only API container.
/// </summary>
public static class NginxVhost
{
    public static string Render(string apiDomain, bool withTls)
    {
        var http = $$"""
            server {
                listen 80;
                listen [::]:80;
                server_name {{apiDomain}};

                location /.well-known/acme-challenge/ {
                    root /var/www/certbot;
                }

                location / {
                    {{(withTls ? "return 301 https://$host$request_uri;" : "return 404;")}}
                }
            }

            """;
        if (!withTls)
            return http;

        return http + $$"""
            server {
                listen 443 ssl http2;
                listen [::]:443 ssl http2;
                server_name {{apiDomain}};

                ssl_certificate /etc/letsencrypt/live/{{apiDomain}}/fullchain.pem;
                ssl_certificate_key /etc/letsencrypt/live/{{apiDomain}}/privkey.pem;

                client_max_body_size 8m;

                location / {
                    proxy_pass http://127.0.0.1:8082;
                    proxy_set_header Host $host;
                    proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
                    proxy_set_header X-Forwarded-Proto $scheme;
                }
            }

            """;
    }
}
