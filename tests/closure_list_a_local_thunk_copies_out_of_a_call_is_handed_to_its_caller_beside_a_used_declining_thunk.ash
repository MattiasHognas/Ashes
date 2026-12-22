// expect: used! 18 15 6 8 12 5000050000 4 1000
// A local thunk returning a call's list of closures copies the list onto the reference-counted
// heap and returns its copy; its caller, copying the list out again, asks for the whole result
// and takes the copy over instead of retaining it. Beside it: an identity over a let-owned list
// read again afterwards, over a consumed fresh list, a thunk over a borrowed list called twice,
// 0, 1, 2 and 100,000 iterations, and 1,000 allocations after the lists are released. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive applyAll gs =
    match gs with
        | [] -> 0
        | g :: rest -> g(1) + applyAll(rest)

let recursive app2 xs ys =
    match xs with
        | [] -> ys
        | x :: r -> x :: app2(r)(ys)

let recursive mapG f xs =
    match xs with
        | [] -> []
        | h :: t -> f(h) :: mapG(f)(t)

let pairUp f xs =
    (let l =
        given (_u) -> mapG(f)(xs)
    in
        let r =
            given (_u) -> mapG(f)(xs)
        in
            match (l(0), r(0)) with
                | (a, b) -> app2(a)(b))

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let id xs = xs

let one f = [f]

let adder (n: Int) =
    given (y: Int) -> y + n

let viaId xs = id(xs)

let wrap n =
    n
    |> adder
    |> one
    |> id

let twice xs =
    (let l =
        given (_u) -> id(xs)
    in
        match (l(0), l(1)) with
            | (a, b) -> applyAll(a) + applyAll(b))

let recursive loop i n acc =
    if i >= n
    then acc
    else
        loop(i + 1)(n)(acc + applyAll(i
        |> adder
        |> one
        |> viaId))

let fs =
    pairUp(given (x) ->
        given (y) -> x + y)([1, 2, 3])

let shared =
    (let a = [adder(1), adder(2)]
    in
        let b = id(a)
        in
            let c = viaId(a)
            in applyAll(a) + applyAll(b) + applyAll(c))

let consumed =
    5
    |> adder
    |> one
    |> viaId
    |> applyAll

let w = wrap(7)

let t =
    (let a = [adder(3)]
    in twice(a) + applyAll(a))

let big = loop(0)(100000)(0)

let small = loop(0)(2)(0) + loop(0)(1)(0) + loop(0)(0)(0)

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(applyAll(fs)) + " " + Ashes.Text.fromInt(shared) + " " + Ashes.Text.fromInt(consumed) + " " + Ashes.Text.fromInt(applyAll(w)) + " " + Ashes.Text.fromInt(t) + " " + Ashes.Text.fromInt(big) + " " + Ashes.Text.fromInt(small) + " " + Ashes.Text.fromInt(noise))
