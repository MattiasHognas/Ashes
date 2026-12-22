// expect: used! 21990232597800
// The same loop beside a used declining helper, called once, its result printed first.
// A tail-modulo-cons loop stores an arena variant per element in a counted tuple and goes round with a list a call rebuilt from the rest, so no copy of one iteration is used for the cells of the next.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

type Ty =
    | TInt
    | TList(Ty)

type Context =
    | slots: List(Int)
    | label: Str
    | bare: Bool

let recursive depthOf (ty: Ty) (acc: Int) =
    match ty with
        | TInt -> acc
        | TList(inner) -> depthOf(inner)(acc + 1)

let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive measure (drops: List((Int, Ty, List(Int), List(Int)))) (total: Int) =
    match drops with
        | [] -> total
        | (p, ty, field, owners) :: rest -> measure(rest)(total + p + 7 * depthOf(ty)(0) + Ashes.Collection.List.length(field) + Ashes.Collection.List.length(owners))

let recursive predsOf (k: Int) (acc: List((Int, Ty))) (prev: Ty) =
    if k == 0
    then acc
    else
        let ty = TList(prev)
        in predsOf(k - 1)((k, ty) :: acc)(ty)

let recursive deepen (ty: Ty) (k: Int) =
    if k == 0
    then ty
    else deepen(TList(ty))(k - 1)

let recursive rewrap (preds: List((Int, Ty))) (k: Int) =
    match preds with
        | [] -> []
        | (p, ty) :: rest -> (p + k, deepen(TInt)(9 + (p + k) % 5)) :: rewrap(rest)(k)

let recursive dropsWith (context: Context) (preds: List((Int, Ty))) =
    match preds with
        | [] -> []
        | (p, ty) :: rest ->
            (p, ty, context.slots, [p + 1]) :: dropsWith(context)(rewrap(rest)(p))

let dropsOf (preds: List((Int, Ty))) (n: Int) = dropsWith(Context(slots = [n, Ashes.Collection.List.length(preds)], label = Ashes.Text.fromInt(n) + "-label", bare = n > 1000))(preds)

let recursive drive (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let drops =
            dropsOf(predsOf(40)([])(TInt))(i)
        in
            let churn =
                []
                |> build(1000)
                |> Ashes.Collection.List.length
            in drive(i - 1)(acc + churn + measure(drops)(0))

0
|> drive(10)
|> Ashes.IO.print
