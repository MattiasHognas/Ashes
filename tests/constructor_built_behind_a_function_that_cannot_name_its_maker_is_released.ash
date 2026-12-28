// expect: 292 388 200 292 292 388 287 785 1660 d55,6;b5;b5;d55,6
// A constructor of a type with several constructors and heap fields, built by a function that is
// called through one that cannot name it (`apply(boxOf)(v)`): as it is, out of a choice of three,
// as a loop's last value, held by a closure, through a second function, and on a parallel worker.
// The caller owns the cell and releases it with its fields. The same function called by its own
// name and by a local one, its results kept in a list, and two of them in a pair keep theirs.
import Ashes.Task.Parallel
type Box =
    | Box(Str)
    | Pair(Str, List(Str))
    | Empty

let boxOf n = Box("b" + Ashes.Text.fromInt(n))

let pick n =
    if n % 3 == 0
    then Empty
    else
        if n % 3 == 1
        then Box("c" + Ashes.Text.fromInt(n))
        else Pair("d" + Ashes.Text.fromInt(n))([Ashes.Text.fromInt(n), Ashes.Text.fromInt(n + 1)])

let find n =
    if n % 2 == 0
    then Some("s" + Ashes.Text.fromInt(n))
    else None

let recursive looped n last =
    if n == 0
    then last
    else looped(n - 1)(Box("l" + Ashes.Text.fromInt(n)))

let held n =
    (let b = boxOf(n)
    in
        given (_x) -> b)

let apply f x = f(x)

let twice f x = (f(x), f(x + 1))

let id x = x

let show b =
    match b with
        | Box(s) -> s
        | Pair(s, xs) -> s + Ashes.Text.join(",")(xs)
        | Empty -> "-"

let found o =
    match o with
        | Some(s) -> s
        | None -> "-"

let viaApply v =
    (let b = apply(boxOf)(v)
    in id(b))

let viaPick v = apply(pick)(v)

let viaLoop v =
    apply(looped(v))(Empty)

let viaHeld v =
    apply(held(v))(v)

let viaTwice v =
    match twice(pick)(v) with
        | (a, b) -> show(a) + show(b)

let viaWorker v =
    match Ashes.Task.Parallel.both(given (_u) -> apply(boxOf)(v))(given (_u) -> apply(find)(v)) with
        | (b, o) -> show(b) + found(o)

let direct v = boxOf(v)

let named v =
    (let f = pick
    in f(v))

let kept v = [apply(pick)(v), apply(boxOf)(v), direct(v), named(v)]

let keptText v =
    v
    |> kept
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(";")

let recursive boxes f n acc =
    if n == 0
    then acc
    else
        boxes(f)(n - 1)(acc + Ashes.Text.byteLength(n
        |> f
        |> show))

let recursive texts f n acc =
    if n == 0
    then acc
    else
        texts(f)(n - 1)(acc + Ashes.Text.byteLength(f(n)))

let recursive line xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> line(rest)(acc + Ashes.Text.fromInt(x) + " ")

let sums = [boxes(viaApply)(100)(0), boxes(viaPick)(100)(0), boxes(viaLoop)(100)(0), boxes(viaHeld)(100)(0), boxes(direct)(100)(0), boxes(named)(100)(0), texts(viaWorker)(60)(0), texts(viaTwice)(100)(0), texts(keptText)(100)(0)]

Ashes.IO.print(line(sums)("") + keptText(5))
