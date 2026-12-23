// expect: start3r9r96g1g23g1g23g1g23g1/start0k1k1k1k1k1/g23g1/k1
// A loop hands its closure parameter on as it is on some iterations and builds a new closure on others,
// so the first iterations may hand on the caller's closure. Called by parallel workers and by the
// function that started them.
// Outside the general contract: the loop's records are not all released.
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

let run (n: Int) =
    answer(fresh(9))(start)(n)

let ys = Ashes.Task.Parallel.map(run)([0, 1, 2, 3, 40])

let recursive kept (f: Int -> Str) (i: Int) =
    if i <= 0
    then f(i)
    else
        if i % 4 == 0
        then kept(f)(i - 1)
        else
            kept(given (k) -> "k" + Ashes.Text.fromInt(i + k))(i - 1)

let runKept (n: Int) = kept(start)(n)

let ks = Ashes.Task.Parallel.map(runKept)([0, 1, 4, 5, 8, 40])

Ashes.IO.print(joinAll("")(ys) + "/" + joinAll("")(ks) + "/" + run(12) + "/" + runKept(8))
