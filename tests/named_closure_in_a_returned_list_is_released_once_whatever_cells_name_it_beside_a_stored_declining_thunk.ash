// expect: 123, 12,123, m212,123,12, 123<123|123, 12,none 1,1,12, 1,;1,12,;12,;12,123,; 1,12,123, 12,12,12. 2400 2893 123, 12,123, m212,123,12, 123<123|123, 12,none 1,1,12, 1,;1,12,;12,;12,123,; 1,12,123,
let thunk f x =
    given (_u) -> f(x)

// Kept in a list, so no counted value may hold a closure of its type.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(num(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (k: Str) -> joinAll("")(xs) + k)

let one (n: Int) =
    (let f = mk(n)
    in [f])

let consed (n: Int) =
    (let f = mk(n)
    in
        let g = mk(n + 1)
        in f :: g :: [])

let mixed (n: Int) =
    (let f = mk(n)
    in ("m" + num(n), [f, mk(n + 1), f]))

let both (n: Int) =
    (let f = mk(n)
    in
        let first = f("<")
        in (first, f, [f]))

let maybe (n: Int) =
    (let f = mk(n)
    in
        if n % 2 == 0
        then Some([f])
        else None)

// The list is used up inside the function, or handed on to another.
let recursive applied fs (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> applied(rest)(acc + f(","))

let inside (n: Int) =
    (let f = mk(n)
    in applied([f, f])("") + f("."))

let onward (n: Int) =
    (let f = mk(n)
    in
        let fs = consed(n)
        in f :: fs)

let recursive hold (n: Int) acc =
    if n == 0
    then acc
    else hold(n - 1)(one(n) :: consed(n) :: acc)

let recursive pushed (n: Int) acc =
    if n == 0
    then acc
    else
        let f = mk(n)
        in pushed(n - 1)(f :: acc)

let recursive total ls (acc: Str) =
    match ls with
        | [] -> acc
        | l :: rest -> total(rest)(applied(l)(acc) + ";")

let ofMixed p =
    match p with
        | (s, fs) -> s + applied(fs)("")

let ofBoth p =
    match p with
        | (s, f, fs) -> s + f("|") + applied(fs)("")

let ofMaybe o =
    match o with
        | Some(fs) -> applied(fs)("")
        | None -> "none"

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        let k = n % 4
        in
            go(n - 1)(acc + Ashes.Text.byteLength(applied(one(k))("") + ofMixed(mixed(k)) + ofBoth(both(k)) + ofMaybe(maybe(k)) + inside(k) + applied(onward(k))("") + total(hold(k)([]))("") + applied(pushed(k)([]))("")))

let o1 = one(3)

let c1 = consed(2)

let m1 = mixed(2)

let b1 = both(3)

let w1 = onward(1)

let h1 = hold(2)([])

let p1 = pushed(3)([])

let noise =
    []
    |> build(1000)
    |> joinAll("")
    |> Ashes.Text.byteLength

let show (u: Int) =
    applied(o1)("") + " " + applied(c1)("") + " " + ofMixed(m1) + " " + ofBoth(b1) + " " + ofMaybe(maybe(2)) + ofMaybe(maybe(3)) + " " + applied(w1)("") + " " + total(h1)("") + " " + applied(p1)("")

Ashes.IO.print(show(0) + " " + inside(2) + " " + num(go(40)(0)) + " " + num(noise) + " " + show(1))
