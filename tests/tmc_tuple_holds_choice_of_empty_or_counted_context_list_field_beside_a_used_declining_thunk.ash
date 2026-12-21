// expect: used! 10220
// The same loop beside a used declining helper, called once, its result printed first.
// A tail-modulo-cons loop over a counted context record builds tuples beside a recursive
// variant (so the tuple stays in the arena) holding the context's field, possibly behind a choice
// with a literal; the context is released once the loop ends and the results are read after
// 1,000 further allocations.
type Ty =
    | TInt
    | TList(Ty)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

type Inner =
    | names: List(Str)
    | depth: Int

type Context =
    | owners: List(Int)
    | slots: List(Int)
    | label: Str
    | inner: Inner
    | bare: Bool

let recursive dropsWith (context: Context) (preds: List((Int, Ty))) =
    match preds with
        | [] -> []
        | (p, ty) :: rest ->
            (p, ty, if context.bare
            then []
            else context.slots, [p + 1]) :: dropsWith(context)(rest)

let dropsOf (preds: List((Int, Ty))) (n: Int) =
    match preds with
        | [] -> []
        | _ ->
            let bare = n > 1000
            in dropsWith(Context(owners = [n], slots = [Ashes.Collection.List.length(preds)], label = Ashes.Text.fromInt(n) + "-label", inner = Inner(names = [Ashes.Text.fromInt(n), "x"], depth = n), bare = bare))(preds)

let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive measure (drops: List((Int, Ty, List(Int), List(Int)))) (total: Int) =
    match drops with
        | [] -> total
        | (p, _ty, field, owners) :: rest ->
            measure(rest)(total + p + Ashes.Collection.List.foldLeft(given (a) ->
                given (b) -> a + b)(0)(field) + Ashes.Collection.List.length(owners))

let recursive drive (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let drops = dropsOf([(7, TInt), (9, TList(TInt))])(i)
        in
            let churn =
                []
                |> build(1000)
                |> Ashes.Collection.List.length
            in drive(i - 1)(acc + churn + measure(drops)(0))

0
|> drive(10)
|> Ashes.IO.print
