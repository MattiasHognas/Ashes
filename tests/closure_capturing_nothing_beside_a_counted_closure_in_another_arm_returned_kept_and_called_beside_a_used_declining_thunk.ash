// expect: n123even1231231231234x1234 123;123;123;1234x1234even;even;n; 8997751 12312345671234567zz1234512345zz123123zz111;12;n;1;12;n;1; 5040used!
// An if or a match picks a closure that captures nothing or one over a fresh list; the picked closure
// is returned, kept in lists, called twice, and carried as the state of a loop.
// Beside a used declining thunk.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let useIt (n: Int) =
    match build(n)([]) with
        | c :: rest ->
            let k =
                given (u: Unit) -> joinAll(c)(rest)
            in k
        | [] ->
            given (u: Unit) -> "n"

let pickOne (n: Int) =
    if n % 2 == 0
    then
        given (u: Unit) -> "even"
    else
        let xs = build(n)([])
        in
            given (u: Unit) -> joinAll("")(xs)

// Picked inside the function that calls it, twice, with a literal that is never returned.
let inside (n: Int) =
    (let f =
        if n % 2 == 0
        then
            given (u: Unit) -> "e"
        else
            let xs = build(n)([])
            in
                given (u: Unit) -> joinAll("")(xs)
    in f(Unit) + f(Unit))

let twice (f: Unit -> Str) = f(Unit) + f(Unit)

let through (f: Unit -> Str) = f

// The same closure held twice, and handed on by an identity.
let held (n: Int) =
    (let f = pickOne(n)
    in [f, through(f), useIt(n)])

let recursive callAll acc fs =
    match fs with
        | [] -> acc
        | f :: rest -> callAll(acc + f(Unit) + ";")(rest)

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let f = pickOne(i % 5)
        in
            loop(i - 1)(acc + Ashes.Text.length(twice(f)) + Ashes.Text.length(useIt(i % 3)(Unit)) + Ashes.Text.length(inside(i % 4)))

// The picked closure is the loop's own state, called after its successor is made.
let recursive swap (i: Int) (f: Unit -> Str) (acc: Str) =
    if i == 0
    then acc + f(Unit)
    else
        let g = pickOne(i)
        in
            swap(i - 1)(g)(acc + Ashes.Text.fromInt(Ashes.Text.length(f(Unit) + g(Unit))))

// The picked closure is bound by a let and becomes the next state, or is kept beside the last one.
let recursive swapLet (i: Int) (f: Unit -> Str) (acc: Str) =
    if i == 0
    then acc + f(Unit)
    else
        let g =
            if i % 2 == 0
            then
                given (u: Unit) -> "z"
            else
                let xs = build(i)([])
                in
                    given (u: Unit) -> joinAll("")(xs)
        in swapLet(i - 1)(g)(acc + f(Unit) + g(Unit))

let recursive keepLet (i: Int) (fs: List(Unit -> Str)) =
    if i == 0
    then fs
    else
        let g =
            match build(i % 3)([]) with
                | c :: rest ->
                    given (u: Unit) -> joinAll(c)(rest)
                | [] ->
                    given (u: Unit) -> "n"
        in keepLet(i - 1)(g :: fs)

let recursive exitPick (i: Int) (n: Int) (acc: Int) =
    if i == 0
    then
        if n % 3 == 0
        then
            given (u: Unit) -> "x"
        else
            let xs = build(n)([])
            in
                given (u: Unit) -> joinAll("")(xs)
    else exitPick(i - 1)(n)(acc + i)

let e4 = exitPick(4)(4)(0)

let e3 = exitPick(4)(3)(0)

let u0 = useIt(0)

let u3 = useIt(3)

let p2 = pickOne(2)

let p3 = pickOne(3)

let hs = held(3)

let he = held(0)

let count = noise(1000)

u0(Unit) + u3(Unit) + p2(Unit) + p3(Unit) + u3(Unit) + p3(Unit) + e4(Unit) + e3(Unit) + e4(Unit) + " " + callAll("")(hs) + e4(Unit) + e3(Unit) + e4(Unit) + callAll("")(he) + " " + swap(6)(p2)("") + " " + swapLet(7)(p3)("") + callAll("")(keepLet(7)([])) + " " + Ashes.Text.fromInt(count + loop(200)(0)) + usedThunk(0) |> Ashes.IO.print
