// expect: 13;18;8;13;9;14;0;13;26;1300000;12;13;1000
// A generic function applies two thunks it knows nothing about and pairs their results: a list of
// closures, a tuple holding one, a closure over a list, a constructor and a list of such lists. The
// function that names the thunks releases what they returned. 0, 1, 2 and 100,000 pairs, and two kept
// ones read after 1,000 further allocations.
let adder (n: Int) =
    given (y: Int) -> y + n

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive applyAll gs =
    match gs with
        | [] -> 0
        | g :: rest -> g(1) + applyAll(rest)

let recursive mapS f xs =
    match xs with
        | [] -> []
        | h :: rest -> f(h) :: mapS(f)(rest)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let pairS t u = (t(Unit), u(Unit))

let four =
    given (_u) -> 4

let adders =
    given (_u) -> mapS(adder)([1, 2, 3])

let list =
    match pairS(four)(adders) with
        | (a, b) -> a + applyAll(b)

let tuple =
    match pairS(four)(given (_u) -> (mapS(adder)([1, 2, 3]), 5)) with
        | (a, (l, n)) -> a + applyAll(l) + n

let overList =
    match pairS(four)(given (_u) ->
        let xs = mapS(num)([1, 2, 3])
        in
            given (y: Int) -> y + Ashes.Collection.List.length(xs)) with
        | (a, b) -> a + b(1)

let some =
    match pairS(four)(given (_u) ->
        [1, 2, 3]
        |> mapS(adder)
        |> Some) with
        | (a, Some(l)) -> a + applyAll(l)
        | (a, None) -> a

let nested =
    match pairS(four)(given (_u) -> [mapS(adder)([1, 2]), mapS(adder)([3])]) with
        | (a, l :: _) -> a + applyAll(l)
        | (a, []) -> a

let named =
    match pairS(four)(given (_u) -> (adder(8), "x" + num(3))) with
        | (a, (f, s)) -> a + f(0) + Ashes.Text.byteLength(s)

let one (i: Int) =
    match pairS(four)(adders) with
        | (a, b) -> a + applyAll(b) + i * 0

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else repeat(n - 1)(acc + one(n))

let keptFirst = pairS(adders)(four)

let keptSecond = pairS(four)(adders)

let sums = [list, tuple, overList, some, nested, named, repeat(0)(0), repeat(1)(0), repeat(2)(0), repeat(100000)(0)]

let noise = churn(1000)([])

let late =
    match (keptFirst, keptSecond) with
        | ((a, k), (_, b)) -> num(applyAll(a) + k - 1) + ";" + num(applyAll(b) + 4)

Ashes.IO.print(Ashes.Text.join(";")(mapS(num)(sums)) + ";" + late + ";" + num(noise))
