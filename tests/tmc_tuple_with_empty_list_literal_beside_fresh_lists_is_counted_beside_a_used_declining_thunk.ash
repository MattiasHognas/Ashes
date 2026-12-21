// expect: used! 10400
// The same loop beside a used declining helper, called once, its result printed first.
// A tail-modulo-cons loop builds tuples of a recursive variant read out of an arena list, an
// empty list, and lists built fresh in each iteration from a counted context's owner table; the
// context is released once the loop ends and the results are read after 1,000 further allocations.
type Ty =
    | TInt
    | TList(Ty)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

type Context =
    | owners: List((Int, Int, List(Str)))
    | label: Str

let recursive depthOf (ty: Ty) (acc: Int) =
    match ty with
        | TInt -> acc
        | TList(inner) -> depthOf(inner)(acc + 1)

let recursive ownerIn (p: Int) (owners: List((Int, Int, List(Str)))) =
    match owners with
        | [] -> (-1, [])
        | (slot, owner, binders) :: rest ->
            if slot == p
            then (owner, binders)
            else ownerIn(p)(rest)

let recursive dropsWith (context: Context) (preds: List((Int, Ty))) =
    match preds with
        | [] -> []
        | (p, ty) :: rest ->
            match ownerIn(p)(context.owners) with
                | (owner, binders) -> (p, ty, [], [owner], [Ashes.Collection.List.length(binders)]) :: dropsWith(context)(rest)

let recursive ownersOf (preds: List((Int, Ty))) =
    match preds with
        | [] -> []
        | (p, _ty) :: rest -> (p, p + 1, ["x", Ashes.Text.fromInt(p)]) :: ownersOf(rest)

let dropsOf (preds: List((Int, Ty))) (n: Int) = dropsWith(Context(owners = ownersOf(preds), label = Ashes.Text.fromInt(n) + "-label"))(preds)

let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive measure (drops: List((Int, Ty, List(Int), List(Int), List(Int)))) (total: Int) =
    match drops with
        | [] -> total
        | (p, ty, empty, owners, counts) :: rest ->
            let sum =
                Ashes.Collection.List.foldLeft(given (a) ->
                    given (b) -> a + b)(0)
            in measure(rest)(total + p + depthOf(ty)(0) + Ashes.Collection.List.length(empty) + sum(owners) + sum(counts))

let recursive drive (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let drops = dropsOf([(7, TInt), (9, TList(TList(TInt)))])(i)
        in
            let churn =
                []
                |> build(1000)
                |> Ashes.Collection.List.length
            in drive(i - 1)(acc + churn + measure(drops)(0))

0
|> drive(10)
|> Ashes.IO.print
