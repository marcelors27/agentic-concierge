CREATE TABLE IF NOT EXISTS travelers (
    id VARCHAR(64) NOT NULL PRIMARY KEY,
    name VARCHAR(255) NOT NULL,
    telegram_chat_id VARCHAR(64) NOT NULL,
    home_city VARCHAR(255) NOT NULL,
    preferred_budget VARCHAR(64) NOT NULL,
    next_trip_destination VARCHAR(255) NULL,
    next_trip_start DATE NULL,
    next_trip_end DATE NULL,
    is_active TINYINT(1) NOT NULL DEFAULT 1,
    created_at TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP
);

CREATE TABLE IF NOT EXISTS traveler_interests (
    traveler_id VARCHAR(64) NOT NULL,
    interest VARCHAR(128) NOT NULL,
    PRIMARY KEY (traveler_id, interest),
    CONSTRAINT fk_traveler_interests_traveler
        FOREIGN KEY (traveler_id) REFERENCES travelers(id)
        ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS traveler_trip_themes (
    traveler_id VARCHAR(64) NOT NULL,
    theme VARCHAR(128) NOT NULL,
    PRIMARY KEY (traveler_id, theme),
    CONSTRAINT fk_traveler_trip_themes_traveler
        FOREIGN KEY (traveler_id) REFERENCES travelers(id)
        ON DELETE CASCADE
);

INSERT INTO travelers (id, name, telegram_chat_id, home_city, preferred_budget, next_trip_destination, next_trip_start, next_trip_end, is_active)
VALUES
    ('trav-ana', 'Ana Oliveira', '100001', 'São Paulo', 'premium', 'Porto', '2024-11-10', '2024-11-17', 1),
    ('trav-bruno', 'Bruno Lima', '100002', 'Rio de Janeiro', 'moderado', 'Lisboa', '2024-12-05', '2024-12-12', 1)
ON DUPLICATE KEY UPDATE
    name = VALUES(name),
    telegram_chat_id = VALUES(telegram_chat_id),
    home_city = VALUES(home_city),
    preferred_budget = VALUES(preferred_budget),
    next_trip_destination = VALUES(next_trip_destination),
    next_trip_start = VALUES(next_trip_start),
    next_trip_end = VALUES(next_trip_end),
    is_active = VALUES(is_active);

INSERT INTO traveler_interests (traveler_id, interest) VALUES
    ('trav-ana', 'gastronomia'),
    ('trav-ana', 'vinho'),
    ('trav-ana', 'história'),
    ('trav-bruno', 'aventura'),
    ('trav-bruno', 'esporte'),
    ('trav-bruno', 'fotografia')
ON DUPLICATE KEY UPDATE interest = VALUES(interest);

INSERT INTO traveler_trip_themes (traveler_id, theme) VALUES
    ('trav-ana', 'gastronomia'),
    ('trav-ana', 'romântico'),
    ('trav-bruno', 'mar'),
    ('trav-bruno', 'aventura')
ON DUPLICATE KEY UPDATE theme = VALUES(theme);
