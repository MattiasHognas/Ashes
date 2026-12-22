// expect: 1zzzzzzzzzzzz7#ab1cd6|cl2os6|ge4ne6|tu5pl6|1000
// A let-bound call handed only a scalar measured from the owner (`fromInt(length(s) + n)`) comes
// before a call that views the owner's bytes; the view still keeps its backing in a record, a
// closure, a generic callee's result and a tuple, read after 1,000 further allocations.
type Holder =
    | Holder(Bytes, Str)

let id (text: Str) = text + ""

let showView (v: Bytes) =
    v
    |> Ashes.Byte.length
    |> Ashes.Byte.subText(v)(0)

let inRecord (n: Int) =
    (let s = id("ab" + Ashes.Text.fromInt(n) + "cd")
    in
        let m = Ashes.Text.fromInt(Ashes.Text.length(s) + n)
        in
            let w = Ashes.Byte.fromText(s)
            in Holder(w)(m))

let inClosure (n: Int) =
    (let s = id("cl" + Ashes.Text.fromInt(n) + "os")
    in
        let m = Ashes.Text.fromInt(Ashes.Text.length(s) + 1)
        in
            let w = Ashes.Byte.fromText(s)
            in
                given (_u: Int) -> (w, m))

let keep x = x

let throughGeneric (n: Int) =
    (let s = id("ge" + Ashes.Text.fromInt(n) + "ne")
    in
        let m = Ashes.Text.fromInt(Ashes.Text.length(s) + 1)
        in
            let w = Ashes.Byte.fromText(s)
            in keep((w, m)))

let inTuple (n: Int) =
    (let s = id("tu" + Ashes.Text.fromInt(n) + "pl")
    in
        let m = Ashes.Text.fromInt(Ashes.Text.length(s) + 1)
        in
            let w = Ashes.Byte.fromText(s)
            in (m, w))

let noise (n: Int) = Ashes.Text.fromInt(n) + "zzzzzzzzzzzz" + Ashes.Text.fromInt(n * 7)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive count xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + count(r)

let r = inRecord(1)

let c = inClosure(2)

let g = throughGeneric(4)

let tp = inTuple(5)

let more = churn(1000)([])

let first =
    match r with
        | Holder(w, m) -> showView(w) + m

let second =
    match c(0) with
        | (w, m) -> showView(w) + m

let third =
    match g with
        | (w, m) -> showView(w) + m

let fourth =
    match tp with
        | (m, w) -> showView(w) + m

Ashes.IO.print(noise(1) + "#" + first + "|" + second + "|" + third + "|" + fourth + "|" + Ashes.Text.fromInt(count(more)))
