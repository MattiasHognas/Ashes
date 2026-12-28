// expect: used! 200000 280 30430 2000 63945 989
// The declining helper is used: called once, its result printed before the rest.
type Action =
    | Action(Int -> Int)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let show (n: Int) = Ashes.Text.fromInt(n)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)("item-" + show(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | x :: r -> Ashes.Text.byteLength(x) + sumLen(r)

let app f = f(0)

let appTwo f k =
    f(churn(k)([]))(k)

let run a k =
    match a with
        | Action(f) -> f(k)

let mk =
    given (v) ->
        let names = churn(5 + v)([])
        in
            Action(given (x) -> x + sumLen(names) * 7)

let staged =
    given (names) ->
        given (k) ->
            let own = churn(k + 1)([])
            in
                Action(given (x) -> x + sumLen(names) + sumLen(own))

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

let mk4 (v: Int) =
    if v % 2 == 0
    then appTwo(staged)(v)
    else mk2(v)

let over (v: Int) =
    (let b = mk3(v)
    in
        Action(given (x) -> run(b)(x)))

let overTwo (v: Int) =
    (let a = app(mk)
    in
        let b = mk3(v)
        in
            Action(given (x) -> run(a)(x) + run(b)(x) + run(a)(x)))

let overStaged (v: Int) =
    (let b = mk4(v)
    in
        Action(given (x) -> run(b)(x) + 1))

let recursive go i n acc =
    if i == n
    then acc
    else
        go(i + 1)(n)(acc + run(over(i % 5))(1) + run(overTwo(i % 5))(1) + run(overStaged(i % 5))(1))

let recursive keep i acc =
    if i == 0
    then acc
    else keep(i - 1)(over(i % 5) :: overTwo(i % 4) :: overStaged(i % 5) :: acc)

let recursive total xs k acc =
    match xs with
        | [] -> acc
        | a :: rest -> total(rest)(k)(acc * 3 % 100003 + run(a)(k))

let picked = [over(1), over(3), overTwo(1), overTwo(4), overStaged(1), overStaged(2)]

let held = keep(9)([])

let noise = churn(2000)([])

Ashes.IO.print(usedThunk(Unit) + " " + show(go(0)(200)(0)) + " " + show(total(picked)(1)(0)) + " " + show(total(held)(1)(0)) + " " + show(Ashes.Collection.List.length(noise)) + " " + show(total(held)(2)(0)) + " " + show(total(picked)(2)(0)))
