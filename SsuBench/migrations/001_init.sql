create table if not exists users (
    id bigserial primary key,
    email text not null unique,
    password_hash text not null,
    role text not null check (role in ('customer','executor','admin')),
    balance integer not null default 0 check (balance >= 0),
    is_blocked boolean not null default false,
    created_at timestamptz not null default now()
);

create table if not exists tasks (
    id bigserial primary key,
    customer_id bigint not null references users(id),
    selected_executor_id bigint references users(id),
    title text not null check (length(title) between 1 and 200),
    description text not null check (length(description) between 1 and 4000),
    price integer not null check (price > 0),
    status text not null check (status in ('draft','published','assigned','completed','confirmed','cancelled')),
    created_at timestamptz not null default now(),
    updated_at timestamptz not null default now()
);

create table if not exists bids (
    id bigserial primary key,
    task_id bigint not null references tasks(id) on delete cascade,
    executor_id bigint not null references users(id),
    message text not null check (length(message) between 1 and 2000),
    status text not null default 'pending' check (status in ('pending','accepted','rejected')),
    created_at timestamptz not null default now(),
    unique (task_id, executor_id)
);

create unique index if not exists ux_bids_one_accepted_per_task
    on bids(task_id)
    where status = 'accepted';

create table if not exists payments (
    id bigserial primary key,
    task_id bigint not null unique references tasks(id),
    customer_id bigint not null references users(id),
    executor_id bigint not null references users(id),
    amount integer not null check (amount > 0),
    created_at timestamptz not null default now()
);
