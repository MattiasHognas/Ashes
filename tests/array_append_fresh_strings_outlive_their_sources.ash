// expect: 3 2000 7 4891
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n * 7919) :: acc)

let withFresh (seed: Int) =
    ["a", "b"]
    |> Ashes.Collection.Array.fromList
    |> Ashes.Collection.Array.append("k" + Ashes.Text.fromInt(seed))

let recursive grow (n: Int) array =
    if n == 0
    then array
    else
        array
        |> Ashes.Collection.Array.append(Ashes.Text.fromInt(n))
        |> grow(n - 1)

let recursive totalBytes (items: List(Str)) (acc: Int) =
    match items with
        | [] -> acc
        | item :: rest -> totalBytes(rest)(acc + Ashes.Text.byteLength(item))

let fresh = withFresh(12345)

let filler = churn(1000)([])

let grown = grow(1000)(Ashes.Collection.Array.empty)

let churned = churn(1000)([])

let last =
    match Ashes.Collection.Array.get(2)(fresh) with
        | None -> 0
        | Some(text) -> Ashes.Text.byteLength(text) + 1

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.Array.length(fresh)) + " " + Ashes.Text.fromInt(filler + churned) + " " + Ashes.Text.fromInt(last) + " " + Ashes.Text.fromInt(totalBytes(Ashes.Collection.Array.toList(grown))(0) + Ashes.Collection.Array.length(grown) * 0 + 1998))
