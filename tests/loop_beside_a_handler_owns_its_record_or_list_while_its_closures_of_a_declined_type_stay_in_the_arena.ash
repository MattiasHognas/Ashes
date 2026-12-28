// expect: 1.2.3.start1,start1,sstart2,start1r0,692/r16,r16r1,sj1j1s6,r1start2g1,692/g23,g23g2,sj1j2j2sj14,g2r2start3g1,692/g23,g23g2,sj1j2j3j4j4sj1j2j38,start1r40,692/used!
// Loops that grow or walk a record or a list beside a chain of closures over it, whose function type a
// thunk kept in a list declines, in a program one of whose parallel workers installs a handler that
// works on after resuming. The record or list is read after the loop and further allocations.
// Outside the general contract: the loops' values are not all released.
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

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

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

let recursive holding (registry: Registry) (held: List(Context)) (f: Int -> Str) (i: Int) =
    if i == 0
    then
        match held with
            | c :: _ -> f(1) + nameOf(c)
            | [] -> f(1)
    else
        let c = Context(registry = registry, depth = i)
        in
            holding(if i % 2 == 0
            then grow(registry)(i)
            else registry)(c :: held)(given (k) ->
                nameOf(c) + Ashes.Text.fromInt(Ashes.Text.byteLength(f(k)) % 7))(i - 1)

let recursive walking (names: List(Str)) (s: Str) (f: Int -> Str) (i: Int) =
    match names with
        | [] -> s + f(2)
        | x :: rest ->
            walking(rest)(s + x)(given (k) ->
                x + s + Ashes.Text.fromInt(Ashes.Text.byteLength(f(k)) % 9))(i + 1)

let recursive paired (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then (registry, f)
    else
        paired(grow(registry)(i))(given (k) -> nameOf(Context(registry = registry, depth = k)) + f(k + 1))(i - 1)

let run (n: Int) =
    (let f =
        drive(fresh(n))(start)(n)
    in
        let z = noise(200)(0)
        in
            match paired(fresh(n))(start)(n % 5) with
                | (r, g) ->
                    f(1) + "," + holding(fresh(n))([])(start)(n) + "," + walking(build(n % 6)([]))("s")(start)(0) + "," + g(1) + nameOf(Context(registry = r, depth = 0)) + "," + Ashes.Text.fromInt(z))

capability Ask =
    | ask : Int -> Int

let under (k: Int) =
    handle let a = Ask.ask(k)
    in Ashes.Text.fromInt(a) with
        | Ask.ask(u) ->
            let r = resume(u)
            in r + "."

let ys = Ashes.Task.Parallel.map(under)([1, 2, 3])

Ashes.IO.print(joinAll("")(ys) + run(0) + "/" + run(1) + "/" + run(2) + "/" + run(40) + "/" + usedThunk(0))
