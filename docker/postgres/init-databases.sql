-- Creates one database and one login per service (ADR-0001, ADR-0012).
-- Runs once, when the postgres-data volume is first created. To run it again, remove that volume.
-- Credentials are for local development only.
-- Role names are quoted because ORDER is a reserved word.

CREATE ROLE "product" LOGIN PASSWORD 'product';
CREATE DATABASE product_db OWNER "product";
REVOKE CONNECT ON DATABASE product_db FROM PUBLIC;

CREATE ROLE "inventory" LOGIN PASSWORD 'inventory';
CREATE DATABASE inventory_db OWNER "inventory";
REVOKE CONNECT ON DATABASE inventory_db FROM PUBLIC;

CREATE ROLE "order" LOGIN PASSWORD 'order';
CREATE DATABASE order_db OWNER "order";
REVOKE CONNECT ON DATABASE order_db FROM PUBLIC;

CREATE ROLE "payment" LOGIN PASSWORD 'payment';
CREATE DATABASE payment_db OWNER "payment";
REVOKE CONNECT ON DATABASE payment_db FROM PUBLIC;

CREATE ROLE "identity" LOGIN PASSWORD 'identity';
CREATE DATABASE identity_db OWNER "identity";
REVOKE CONNECT ON DATABASE identity_db FROM PUBLIC;

CREATE ROLE "cart" LOGIN PASSWORD 'cart';
CREATE DATABASE cart_db OWNER "cart";
REVOKE CONNECT ON DATABASE cart_db FROM PUBLIC;

CREATE ROLE "notification" LOGIN PASSWORD 'notification';
CREATE DATABASE notification_db OWNER "notification";
REVOKE CONNECT ON DATABASE notification_db FROM PUBLIC;
