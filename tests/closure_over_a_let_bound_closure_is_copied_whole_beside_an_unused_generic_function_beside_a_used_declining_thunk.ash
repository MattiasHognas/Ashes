// expect: used! 87! y5y58! 236! <q2><q3>2! 4!11 211!,412!,613!, 3123 1000 87!y5y58! 211!,412!,613!,
// The declining helper is used: called once, its result printed before the rest.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let num (n: Int) = Ashes.Text.fromInt(n)

let tagOf (n: Int) =
    if n == 0
    then "none"
    else num(n) + "!"

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("item-" + num(n) :: acc)

// Never called: its closures keep their open types, which no counted value may hold.
let unused y (n: Int) =
    (let tag = tagOf(n)
    in
        let dbl (u: Int) = y + y
        in
            let deep (u: Int) = dbl(u)
            in
                let pairUp (u: Int) = (deep(u), tag)
                in (pairUp, 1))

let two y (n: Int) =
    (let tag = tagOf(n)
    in
        let dbl (u: Int) = y + y
        in
            let deep (u: Int) = dbl(u)
            in
                let pairUp (u: Int) = (deep(u), tag)
                in (pairUp, n))

let three (y: Int) (n: Int) =
    (let tag = tagOf(n)
    in
        let first (u: Int) = y + u
        in
            let second (u: Int) = first(u) * 2
            in
                let third (u: Int) = second(u) + 1
                in
                    let pairUp (u: Int) = (third(u), tag)
                    in (pairUp, n))

let text (y: Str) (n: Int) =
    (let tag = tagOf(n)
    in
        let quoted (u: Int) = "<" + y + num(u) + ">"
        in
            let again (u: Int) = quoted(u) + quoted(u + 1)
            in
                let pairUp (u: Int) = (again(u), tag)
                in (pairUp, n))

let alone (y: Int) (n: Int) =
    (let tag = tagOf(n)
    in
        let dbl (u: Int) = y + y
        in
            let deep (u: Int) = dbl(u) + u
            in
                given (u: Int) ->
                    tag + num(deep(u)))

let ofInt p =
    match p with
        | (f, n) ->
            match f(n) with
                | (v, t) -> num(v) + t

let ofText p =
    match p with
        | (f, n) ->
            match f(n) with
                | (v, t) -> v + t

let recursive go (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        go(i - 1)(acc + Ashes.Text.byteLength(ofInt(two(i)(i)) + ofInt(three(i)(i)) + ofText(text(num(i))(i)) + alone(i)(i)(i)))

let recursive keep (i: Int) acc =
    if i == 0
    then acc
    else keep(i - 1)(two(i)(i + 10) :: acc)

let recursive total xs (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + ofInt(x) + ",")

let i = two(4)(7)

let s = two("y" + num(5))(8)

let held = keep(3)([])

let noise = churn(1000)([])

let show =
    ofInt(i) + " " + ofText(s) + " " + ofInt(three(5)(6)) + " " + ofText(text("q")(2)) + " " + alone(3)(4)(5)

Ashes.IO.print(usedThunk(Unit) + " " + show + " " + total(held)("") + " " + num(go(100)(0)) + " " + num(Ashes.Collection.List.length(noise)) + " " + ofInt(i) + ofText(s) + " " + total(held)(""))
