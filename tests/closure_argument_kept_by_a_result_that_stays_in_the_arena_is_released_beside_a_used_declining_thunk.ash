// expect: used! 12/1/ 123/1/ 1234/1/ 1234/12/ 1/12121234/12 12345? | 12/1/ 123/1/ 1234/1/ 1234/12/ 1/12121234/12 12345? | 1234. | 123s 123/1/ | 0 8 18 800000 | 2893
// A counted closure handed to a call whose result keeps it (a list, a Maybe or a closure) is
// released by its caller: a fresh one behind the call, a let or top-level one by its owner, which
// still calls it afterwards. A loop of 0, 1, 2 and 100,000 iterations. The results are read twice
// after 1,000 further allocations.
// Beside a used declining thunk: the thunk is only called, never stored.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (k: Str) -> joinAll("")(xs) + k)

let recursive runAll (acc: Str) (fs: List(Str -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest -> runAll(acc + f("/"))(rest)

let consed (g: Str -> Str) (n: Int) = g :: mk(n) :: []

let listed (g: Str -> Str) (n: Int) = [g, mk(n)]

let some (g: Str -> Str) = Some(g)

let runSome (f: Maybe(Str -> Str)) =
    match f with
        | Some(g) -> g("?")
        | None -> "none"

let wrap (g: Str -> Str) =
    (let ys = build(2)([])
    in
        given (k: Str) -> g(k) + joinAll("")(ys))

let ofLet (n: Int) =
    (let shared = mk(n)
    in
        let first = listed(shared)(1)
        in shared("s") :: runAll("")(first) :: [])

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let s = mk(i % 3)
        in
            loop(i - 1)(acc + Ashes.Text.byteLength(runAll("")(listed(s)(1)) + runSome(1
            |> mk
            |> some) + s(".")))

let shared = mk(4)

let lists =
    [consed(mk(2))(1), listed(mk(3))(1), consed(shared)(1), listed(shared)(2), [1
    |> mk
    |> wrap
    |> wrap, wrap(shared)]]

let held =
    5
    |> mk
    |> some

let spare = noise(1000)

let show (u: Unit) =
    Ashes.Text.join(" ")(Ashes.Collection.List.map(runAll(""))(lists)) + " " + runSome(held)

let counts =
    [0, 1, 2, 100000]
    |> Ashes.Collection.List.map(given (n) ->
        0
        |> loop(n)
        |> Ashes.Text.fromInt)
    |> Ashes.Text.join(" ")

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " | " + shared(".") + " | " + Ashes.Text.join(" ")(ofLet(3)) + " | " + counts + " | " + Ashes.Text.fromInt(spare))
