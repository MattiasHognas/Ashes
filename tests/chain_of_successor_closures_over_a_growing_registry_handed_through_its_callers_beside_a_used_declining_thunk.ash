// expect: g23 start1 r16 g23 g23 g23;g23; g23g1 6835
// Each iteration's successor closure captures a let-bound record over the registry the loop grows and
// the previous closure. The chain is returned by the loop, through a wrapper, from an if and in a
// list, used up by its maker, or called by the loop itself, and called after further allocations.
// Beside a used declining thunk, whose result's length is added to the printed total.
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

let usedLength =
    Unit
    |> usedThunk
    |> Ashes.Text.byteLength

type Registry =
    | names: List(Str)

type Context =
    | registry: Registry
    | depth: Int

let nameOf (context: Context) =
    match context.registry with
        | Registry { names = names } ->
            match names with
                | [] -> "none"
                | first :: _ -> first

let fresh (i: Int) = Registry(names = ["r" + Ashes.Text.fromInt(i), "s" + Ashes.Text.fromInt(i)])

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let grow (registry: Registry) (i: Int) =
    match registry with
        | Registry { names = names } -> Registry(names = "g" + Ashes.Text.fromInt(i) :: names)

let recursive drive (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f
    else
        let context = Context(registry = registry, depth = i)
        in
            drive(grow(registry)(i))(given (k) ->
                nameOf(context) + Ashes.Text.fromInt(Ashes.Text.byteLength(f(k)) % 7))(i - 1)

let start (k: Int) = "start" + Ashes.Text.fromInt(k)

// The chain passes through a wrapper, which hands its owners on.
let chain (n: Int) =
    drive(fresh(n))(start)(n)

// One of two chains, picked at run time.
let pick (n: Int) =
    if n % 2 == 0
    then chain(n)
    else
        drive(fresh(n + 100))(start)(n + 1)

// The chain is used up in the function that made it.
let local (n: Int) =
    (let f =
        drive(fresh(n))(start)(n)
    in
        let z = noise(20)(0)
        in
            Ashes.Text.byteLength(f(z)) + z)

// Kept in a list beside its result.
let both (n: Int) = [chain(n), pick(n + 1)]

// The loop itself calls the chain; the context is built on some iterations only.
let recursive answer (registry: Registry) (f: Int -> Str) (i: Int) =
    if i <= 0
    then f(3) + nameOf(Context(registry = registry, depth = 0))
    else
        if i % 3 == 0
        then
            answer(grow(registry)(i))(f)(i - 1)
        else
            let context = Context(registry = registry, depth = i)
            in
                answer(grow(registry)(i))(given (k) ->
                    nameOf(context) + Ashes.Text.fromInt(Ashes.Text.byteLength(f(k)) % 7))(i - 1)

let recursive repeat (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let p = pick(i % 5)
        in
            repeat(i - 1)(acc + local(i % 4) + Ashes.Text.byteLength(p(i)))

let recursive callAll (fs: List(Int -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> callAll(rest)(acc + f(9) + ";")

let g =
    drive(fresh(5000))(start)(2000)

let c0 = chain(0)

let c1 = chain(1)

let c2 = chain(2)

let p = pick(7)

let b = both(6)

let q = noise(1000)(0)

Ashes.IO.print(g(7) + " " + c0(1) + " " + c1(1) + " " + c2(1) + " " + p(1) + " " + callAll(b)("") + " " + answer(fresh(9))(start)(20) + " " + Ashes.Text.fromInt(q + repeat(50)(0) + usedLength))
