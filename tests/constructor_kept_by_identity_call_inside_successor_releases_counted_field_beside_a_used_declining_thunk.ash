// expect: used! 10480
// The same loop beside a used declining helper, called once, its result printed first.
type Kind =
    | ConcatN(Int, List(Int), Bool)
    | Other(Int)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let partsOf (left: Int) (right: Int) = [left, right, left + right]

let wrap (folded: Kind) (acc: List(Kind)) = folded :: acc

let keep (folded: Kind) = folded

let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive collect (insts: List(Int)) (acc: List(Kind)) =
    match insts with
        | [] -> acc
        | x :: tail ->
            let parts = partsOf(x)(x + 1)
            in
                let folded = ConcatN(x)(parts)(true)
                in
                    acc
                    |> wrap(keep(folded))
                    |> collect(tail)

let recursive total (kinds: List(Kind)) (sum: Int) =
    match kinds with
        | [] -> sum
        | ConcatN(_, parts, _) :: rest ->
            total(rest)(sum + Ashes.Collection.List.foldLeft(given (a) ->
                given (b) -> a + b)(0)(parts))
        | Other(n) :: rest -> total(rest)(sum + n)

let recursive drive (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let kinds = collect([1, 2, 3, 4])([])
        in
            let churn =
                []
                |> build(1000)
                |> Ashes.Collection.List.length
            in drive(i - 1)(acc + churn + total(kinds)(0))

0
|> drive(10)
|> Ashes.IO.print
