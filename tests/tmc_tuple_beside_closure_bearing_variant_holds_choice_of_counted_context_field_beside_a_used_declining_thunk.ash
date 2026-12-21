// expect: used! 11290
// The same loop beside a used declining helper, called once, its result printed first.
// A tail-modulo-cons loop pairs each element of an arena list of recursive variants, one of whose
// constructors holds a closure, with a choice of a counted context record's field; the context is
// released once the loop ends, and the variants and the field are read after 1,000 further
// allocations.
type Ty =
    | TInt
    | TList(Ty)
    | TFn(Int -> Int)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

type Context =
    | slots: List(Int)
    | label: Str
    | bare: Bool

let recursive depthOf (ty: Ty) (acc: Int) =
    match ty with
        | TInt -> acc
        | TList(inner) -> depthOf(inner)(acc + 1)
        | TFn(f) -> f(acc)

let recursive dropsWith (context: Context) (preds: List((Int, Ty))) =
    match preds with
        | [] -> []
        | (p, ty) :: rest ->
            (p, ty, if context.bare
            then []
            else context.slots, [p + 1]) :: dropsWith(context)(rest)

let recursive predsOf (k: Int) (acc: List((Int, Ty))) (prev: Ty) =
    if k == 0
    then acc
    else
        let ty = TList(prev)
        in predsOf(k - 1)((k, ty) :: acc)(ty)

let dropsOf (preds: List((Int, Ty))) (n: Int) = dropsWith(Context(slots = [n, Ashes.Collection.List.length(preds)], label = Ashes.Text.fromInt(n) + "-label", bare = n > 1000))(preds)

let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive measure (drops: List((Int, Ty, List(Int), List(Int)))) (total: Int) =
    match drops with
        | [] -> total
        | (p, ty, field, owners) :: rest ->
            measure(rest)(total + p + depthOf(ty)(0) + Ashes.Collection.List.foldLeft(given (a) ->
                given (b) -> a + b)(0)(field) + Ashes.Collection.List.length(owners))

let recursive drive (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let drops =
            dropsOf(predsOf(6)([])(TList(TFn(given (x: Int) -> x + 1))))(i)
        in
            let churn =
                []
                |> build(1000)
                |> Ashes.Collection.List.length
            in drive(i - 1)(acc + churn + measure(drops)(0))

0
|> drive(10)
|> Ashes.IO.print
