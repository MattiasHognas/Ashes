// expect: used! 234 43001043 108001108 2 46 42 0 154 137161232 234
// `mk2` returns an Action over a closure that captured another Action a call handed over. Asked by
// its caller, it hands over a counted copy of the cell whose closure holds references of its own to
// every capture, and releases the inner Action and the list the closure read: a chosen maker, two
// captured Actions, a type whose other constructor holds only text, results read again after
// further allocations, and a loop.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type Action =
    | Action(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let app f = f(0)

let mk =
    given (v) ->
        let names = churn(5 + v)([])
        in
            Action(given (x) -> x + sumLen(names) * 7)

let run a k =
    match a with
        | Action(f) -> f(k)

let mk2 (v: Int) =
    (let names = churn(4 + v)([])
    in
        let inner = app(mk)
        in
            Action(given (x) -> x + sumLen(names) + run(inner)(x)))

let mk3 (v: Int) =
    if v > 2
    then app(mk)
    else mk2(v)

let recursive total xs k acc =
    match xs with
        | [] -> acc
        | a :: rest -> total(rest)(k)(acc + run(a)(k))

let twoInner v =
    (let a = app(mk)
    in
        let b = mk3(v)
        in
            Action(given (x) -> run(a)(x) + run(b)(x) + run(a)(x)))

let plain v =
    Action(given (x) -> x + v)

type Job =
    | Text(Str)
    | Work(Str, Int -> Int, Int)

let job v =
    (let inner = app(mk)
    in
        if v % 3 == 0
        then Text(Ashes.Text.fromInt(v) + "t")
        else
            if v % 3 == 1
            then
                Work(Ashes.Text.fromInt(v) + "w")(given (x) -> run(inner)(x) + v)(v)
            else
                Work("two")(given (x) -> x + run(inner)(1))(2))

let runJob j k =
    match j with
        | Text(s) -> Ashes.Text.byteLength(s)
        | Work(s, f, n) -> Ashes.Text.byteLength(s) + f(k) + n

let reread a =
    (let first = run(a)(1)
    in
        let noise = churn(1000)([])
        in first * 1000000 + sumLen(noise) + run(a)(1))

let recursive go i n acc =
    if i == n
    then acc
    else
        go(i + 1)(n)(acc + run(mk2(i % 4))(i % 9) + run(twoInner(i % 5))(1) + runJob(job(i))(3))

let many = [mk2(1), mk3(1), mk3(3), twoInner(1)]

let text n = Ashes.Text.fromInt(n)

Ashes.IO.print(usedThunk(Unit) + " " + text(total(many)(1)(0)) + " " + text(2
|> mk2
|> reread) + " " + text(3
|> twoInner
|> reread) + " " + text(runJob(job(3))(1)) + " " + text(runJob(job(4))(1)) + " " + text(runJob(job(5))(1)) + " " + text(go(0)(0)(0)) + " " + text(go(0)(1)(0)) + " " + text(go(0)(20000)(0)) + " " + text(total(many)(1)(0)))
