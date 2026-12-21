// expect: lo wo|hello|hello world|wor|5:hello|xx|1000
// A let-bound call handed a text owner through an argument that can carry its bytes may return a
// view of them: a substring, a trimmed string kept in a constructor, a generic callee returning its
// argument, a tuple holding the owner beside a scalar, a call handed the owner and a scalar measured
// from it, and a closure reading the owner. Each result is read after 1,000 further allocations.
type Box =
    | Box(Str)

let churn n =
    (let recursive go k acc =
        match k with
            | 0 -> acc
            | _ -> go(k - 1)(Ashes.Text.fromInt(k) :: acc)
    in go(n)([]))

let fresh tag = "  hello world " + tag

let viaSubstring u =
    (let owner = fresh(u)
    in
        let v = Ashes.Text.substring(owner)(5)(5)
        in [v])

let viaBox u =
    (let owner = fresh(u)
    in
        let v =
            5
            |> Ashes.Text.take(Ashes.Text.trim(owner))
            |> Box
        in [v])

let pick a b = a

let viaGeneric u =
    (let owner =
        u
        |> fresh
        |> Ashes.Text.trim
    in
        let v =
            owner
            |> Ashes.Text.length
            |> pick(owner)
        in [v])

let second p =
    match p with
        | (_, b) -> b

let viaTuple u =
    (let owner = fresh(u)
    in
        let v = second((Ashes.Text.length(owner), Ashes.Text.drop(owner)(8)))
        in [Ashes.Text.take(v)(3)])

let viaMixed u =
    (let owner =
        u
        |> fresh
        |> Ashes.Text.trim
    in
        let v = Ashes.Text.take(owner)(Ashes.Text.length(owner) - 6)
        in
            [Ashes.Text.fromInt(Ashes.Text.length(v)) + ":" + v])

let apply f = f(0)

let viaClosure u =
    (let owner = fresh(u)
    in
        let v =
            apply(given (_k) -> Ashes.Text.drop(owner)(14))
        in [v])

let first xs =
    match xs with
        | x :: _ -> x
        | [] -> "?"

let firstBox xs =
    match xs with
        | Box(x) :: _ -> x
        | [] -> "?"

let recursive count xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + count(r)

let a = viaSubstring("")

let b = viaBox("")

let c = viaGeneric("")

let d = viaTuple("")

let e = viaMixed("")

let f = viaClosure("xx")

let noise = churn(1000)
in
    Ashes.IO.print(first(a) + "|" + firstBox(b) + "|" + first(c) + "|" + first(d) + "|" + first(e) + "|" + first(f) + "|" + Ashes.Text.fromInt(count(noise)))
