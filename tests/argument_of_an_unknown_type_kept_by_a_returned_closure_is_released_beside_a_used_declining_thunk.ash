// expect: used! 1,2,3, 5430 1,2,3,
// The declining helper is used: called once, its result printed before the rest.
type Item =
    | Item(Str, List(Str))

type Tree =
    | Leaf
    | Node(Tree, Str, Tree)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive join (acc: Str) xs =
    match xs with
        | [] -> acc
        | h :: r -> join(acc + h + ",")(r)

let recursive build (n: Int) =
    if n <= 0
    then Leaf
    else
        Node(build(n - 1))("k" + Ashes.Text.fromInt(n))(Leaf)

let recursive show tree =
    match tree with
        | Leaf -> "."
        | Node(l, k, r) -> show(l) + k + show(r)

let itemText item =
    match item with
        | Item(name, xs) -> name + join("")(xs)

// The callee leaves the argument's type open and keeps it in the closure it returns.
let delay f x =
    given (_u) -> f(x)

let delayTwo f x g y =
    given (_u) -> f(x) + g(y)

let const x _y = x

let pairOf f x = (f, delay(f)(x))

let tag (n: Int) = "t" + Ashes.Text.fromInt(n)

let run f = f(Unit)

let ofList (n: Int) =
    (let xs = churn(n % 3 + 2)([])
    in
        delay(join(""))(xs))

let usedAfter (n: Int) =
    (let xs = churn(n % 3 + 2)([])
    in
        let f =
            delay(join(""))(xs)
        in (join("u")(xs), f))

let ofStr (n: Int) =
    (n, n
    |> tag
    |> delay(given (s: Str) -> s + "!"))

let ofItem (n: Int) =
    []
    |> churn(2)
    |> Item(tag(n))
    |> delay(itemText)
    |> Some

let ofTree (n: Int) =
    [n % 3 + 1
    |> build
    |> delay(show), delay(show)(Leaf)]

let both (n: Int) =
    (let xs = churn(n % 2 + 1)([])
    in
        (n, 2
        |> build
        |> delayTwo(join("a"))(xs)(show)))

let through (n: Int) =
    []
    |> churn(n % 2 + 1)
    |> pairOf(join("p"))

let onward (n: Int) =
    match usedAfter(n) with
        | (s, f) -> (s + "o", f)

let readPair p =
    match p with
        | (n, f) ->
            n + Ashes.Text.byteLength(run(f))

let readUsed p =
    match p with
        | (s, f) -> Ashes.Text.byteLength(s + run(f))

let readSome o =
    match o with
        | Some(f) ->
            f
            |> run
            |> Ashes.Text.byteLength
        | None -> 0

let recursive readAll fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            readAll(rest)(acc + Ashes.Text.byteLength(run(f)))

let readThrough p =
    match p with
        | (_, f) ->
            f
            |> run
            |> Ashes.Text.byteLength

let recursive keep maker (n: Int) acc =
    if n == 0
    then acc
    else keep(maker)(n - 1)(maker(n) :: acc)

let recursive keepClosures (n: Int) acc =
    if n == 0
    then acc
    else
        keepClosures(n - 1)(ofList(n) :: delay(join("k"))(churn(2)([])) :: acc)

let recursive total read ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> total(read)(rest)(acc + read(p))

let recursive refill f (n: Int) =
    if n == 0
    then
        f
        |> run
        |> Ashes.Text.byteLength
    else
        refill([]
        |> churn(n % 3 + 1)
        |> delay(join("r")))(n - 1)

let round (n: Int) =
    Ashes.Text.byteLength(run(ofList(n)) + const(tag(n))(churn(2)([]))) + readUsed(usedAfter(n)) + readUsed(onward(n)) + readPair(ofStr(n)) + readSome(ofItem(n)) + readAll(ofTree(n))(0) + readPair(both(n)) + readThrough(through(n)) + total(readUsed)(keep(usedAfter)(3)([]))(0) + readAll(keepClosures(3)([]))(0) + refill(ofList(n))(5)

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else go(n - 1)(acc + round(n))

let kept = keep(usedAfter)(6)([])

let first = ofList(4)

Ashes.IO.print(usedThunk(Unit) + " " + run(first) + " " + Ashes.Text.fromInt(go(30)(0) + total(readUsed)(kept)(0) + total(readPair)(keep(ofStr)(6)([]))(0)) + " " + run(first))
