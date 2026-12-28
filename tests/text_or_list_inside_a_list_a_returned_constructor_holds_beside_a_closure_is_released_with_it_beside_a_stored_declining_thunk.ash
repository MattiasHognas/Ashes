// expect: tt1,tmidt12t121,t3,ta,tf,tt1 t1t11,t1midt123t1231,1t14,t1,t1t1f,t1t11 t12t121,t12midt1234t12341,12t125,t12b.t12,t12f,t12t121 t123t1231,t123midt12345t123451,123t1236,t123a,t123t123f,t123t1231 3324 used!
// A function returns a constructor beside a closure over a list literal that names a text or a list it
// built, also nested, from one of several branches, or beside a name matched out of that very list.
// The constructor or the name is read after further allocations.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(i :: acc)

let recursive texts (i: Int) acc =
    if i <= 0
    then acc
    else texts(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let same x = x

let noise (k: Int) =
    []
    |> texts(k)
    |> joinAll("")
    |> Ashes.Text.length

let settle (k: Int) (s: Str) =
    if noise(k) < 0
    then "never"
    else s

let mk (n: Int) =
    (let xs = texts(n)([])
    in
        given (k: Int) -> joinAll("")(xs) + Ashes.Text.fromInt(k))

let addTo (xs: List(Str)) (k: Int) = joinAll("")(xs) + Ashes.Text.fromInt(k)

type Box =
    | Full(List(Str), Int -> Str)
    | Deep(List(List(Str)), Int -> Str)
    | Plain(Str)

let textOf (n: Int) =
    []
    |> texts(n % 6)
    |> joinAll("t")

let full (n: Int) =
    (let s = textOf(n)
    in
        Full([s])(given (k: Int) -> s + Ashes.Text.fromInt(k)))

let pair (n: Int) =
    (let s = textOf(n)
    in
        let u = textOf(n + 2)
        in
            Full([s, "mid", u])(given (k: Int) -> u + Ashes.Text.fromInt(k)))

let deep (n: Int) =
    (let xs = texts(n % 5)([])
    in
        let s = textOf(n)
        in
            Deep([xs, [s]])(given (k: Int) -> Ashes.Text.fromInt(k + n)))

let branched (n: Int) =
    (let s = textOf(n)
    in
        if n % 3 == 0
        then
            Full([s])(given (k: Int) -> "a")
        else
            if n % 3 == 1
            then Plain(s)
            else
                Deep([[s, "b"]])(given (k: Int) -> s))

// The first constructor is matched here, and another holding its text or list is returned.
let reread (n: Int) =
    (let s = textOf(n)
    in
        let first =
            Full([s])(given (k: Int) -> "f")
        in
            match first with
                | Full(x :: rest, f) ->
                    if n % 2 == 0
                    then first
                    else
                        Deep([[x], rest])(given (k: Int) -> x + f(k))
                | _ -> first)

let unpack (b: Box) =
    match b with
        | Full(xs, f) -> joinAll("")(xs) + f(1)
        | Deep(xss, f) ->
            match xss with
                | [] -> f(2)
                | xs :: more ->
                    joinAll("")(xs) + (match more with
                        | [] -> "."
                        | ys :: _ -> joinAll("")(ys)) + f(3)
        | Plain(s) -> s

let run (n: Int) =
    (let a = full(n)
    in
        let b = pair(n)
        in
            let c = deep(n)
            in
                let d = branched(n)
                in
                    let e = reread(n)
                    in settle(200)("") + unpack(a) + "," + unpack(b) + "," + unpack(c) + "," + unpack(d) + "," + unpack(e) + "," + unpack(a))

let recursive repeat (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        repeat(i - 1)(acc + Ashes.Text.length(run(i)))

Ashes.IO.print(run(0) + " " + run(1) + " " + run(2) + " " + run(3) + " " + Ashes.Text.fromInt(repeat(60)(0)) + " " + usedThunk(0))
