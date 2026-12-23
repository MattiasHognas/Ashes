// expect: 0 5 10 50000 0 3 6 30000 0 4 6 30000 0 2 4 20000 8 1000
// A loop's next accumulator is a cell consed onto a call's list result, `Name("k") :: append([x])(acc)`,
// and the element type has a constructor with a function field, so the cell is built in the arena and
// copied at the back edge. The copy took its own reference to the call's result and the result's own
// reference was left behind, with the whole list, at every iteration. The tail is an append onto the
// accumulator, a function returning the accumulator itself, a function choosing between the two, and
// a cell whose head is a function value. Loops run zero, one, two and ten thousand times, and lists
// kept at the top level are read after a thousand further allocations.
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Fn(Int -> Int)

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let recursive total xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let same (xs: List(R)) = xs

let choose (i: Int) (xs: List(R)) =
    if i % 2 == 0
    then Ashes.Collection.List.append([Jobs(["a", "b"])])(xs)
    else xs

let recursive appended (i: Int) (n: Int) acc =
    if i == n
    then acc
    else appended(i + 1)(n)(Name("k") :: Ashes.Collection.List.append([Name("j"), Jobs(["a", "b", "c"])])(acc))

let recursive returned (i: Int) (n: Int) acc =
    if i == n
    then acc
    else returned(i + 1)(n)(Name("key") :: same(acc))

let recursive chosen (i: Int) (n: Int) acc =
    if i == n
    then acc
    else chosen(i + 1)(n)(Name("ab") :: choose(i)(acc))

let recursive functions (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        functions(i + 1)(n)(Fn(given (x) -> x + 1) :: Ashes.Collection.List.append([Name("j")])(acc))

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let sizes run =
    Ashes.Text.fromInt(total(run(0)(0)([]))(0)) + " " + Ashes.Text.fromInt(total(run(0)(1)([]))(0)) + " " + Ashes.Text.fromInt(total(run(0)(2)([]))(0)) + " " + Ashes.Text.fromInt(total(run(0)(10000)([]))(0))

let keptAppended = appended(0)(2)([])

let keptFunctions = functions(0)(2)([])

let churn =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(sizes(appended) + " " + sizes(returned) + " " + sizes(chosen) + " " + sizes(functions) + " " + Ashes.Text.fromInt(total(keptAppended)(0) + total(keptFunctions)(0) - 6) + " " + Ashes.Text.fromInt(churn))
