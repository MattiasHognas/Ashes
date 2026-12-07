// expect: w7 len=2 checksum=500500
// A string parameter read by a concatenation and stored in the record the function returns,
// behind let bindings: the record takes the owned parameter over, so it is not released
// behind the result. The caller passes a fresh string nothing else holds and reads the
// record after further allocations.
type Tagged =
    | name: Str
    | size: Int

let tag (label: Str) =
    (let shown = "tag " + label
    in
        let size = Ashes.Text.byteLength(shown) - 4
        in Tagged(name = label, size = size))

let recursive churn n total =
    if n == 0
    then total
    else churn(n - 1)(total + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "x") * 0 + n)

let tagged = tag("w" + Ashes.Text.fromInt(7))

let checksum = churn(1000)(0)

Ashes.IO.print(tagged.name + " len=" + Ashes.Text.fromInt(tagged.size) + " checksum=" + Ashes.Text.fromInt(checksum))
