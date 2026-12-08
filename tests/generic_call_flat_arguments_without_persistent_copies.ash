// expect: 401 1200 1000 200
// Unit, Bytes and a tuple of Ints passed to a generic parameter are no longer copied into the
// persistent region: Unit is the shared immortal cell, Bytes and the tuple are reference-counted
// copies handed over and released once the call's result was copied out. Each source is released
// right after its call, and each result is read only after a thousand further allocations.
import Ashes.Collection.Map
let keep x = x

let pairWith x y = (x, y)

let recursive churn (n: Int) (acc: Int) =
    if n == 0
    then acc
    else churn(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "-") % 2)

let unitRound (n: Int) =
    (let pair = pairWith(n)(Unit)
    in
        let noise = churn(1000)(0)
        in
            match pair with
                | (k, _) -> k % 3 + 1 + noise * 0)

let bytesRound (n: Int) =
    (let kept =
        "b" + Ashes.Text.fromInt(n % 10) + "yz"
        |> Ashes.Byte.fromText
        |> keep
    in
        let noise = churn(1000)(0)
        in
            Ashes.Byte.length(kept) + noise * 0 + (if Ashes.Byte.subText(kept)(2)(2) == "yz"
            then 2
            else 0))

let tupleRound (n: Int) =
    (let table = Ashes.Collection.Map.setInt(n % 7)((n, n + 1))(Ashes.Collection.Map.empty)
    in
        let noise = churn(1000)(0)
        in
            match Ashes.Collection.Map.getInt(n % 7)(table) with
                | None -> 0
                | Some((a, b)) -> b - a + 4 + noise * 0)

let recursive rounds (n: Int) (units: Int) (bytes: Int) (tuples: Int) =
    if n == 0
    then Ashes.Text.fromInt(units) + " " + Ashes.Text.fromInt(bytes) + " " + Ashes.Text.fromInt(tuples) + " " + Ashes.Text.fromInt(200)
    else rounds(n - 1)(units + unitRound(n))(bytes + bytesRound(n))(tuples + tupleRound(n))

0
|> rounds(200)(0)(0)
|> Ashes.IO.print
