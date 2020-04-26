namespace SslTerm.Util
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Org.BouncyCastle.Asn1.X509;
    using Org.BouncyCastle.Crypto;
    using Org.BouncyCastle.OpenSsl;
    using Org.BouncyCastle.Pkcs;
    using Org.BouncyCastle.X509;

    /// <summary>Contains helper functions for processing SSL certificates.</summary>
    public static class Certificates
    {
        /// <summary>Represents a SSL domain to serve.</summary>
        public class Bundle
        {
            /// <summary>Gets or sets RSA private key to sign the ServerCertificate.</summary>
            public AsymmetricKeyParameter PrivateKey { get; set; }

            /// <summary>Gets or sets the leaf certificate in the chain that is signed by the PrivateKey.</summary>
            public X509Certificate ServerCertificate { get; set; }

            /// <summary>Gets or sets certificate chain, containing the ServerCertificate + intermediate certificates.</summary>
            public X509CertificateEntry[] Chain { get; set; }

            /// <summary>
            /// Read a file and attempt to parse it.
            ///
            /// it can handle pkcs12 files.
            /// </summary>
            /// <param name="fileContent">contents of a file, read as bytes.</param>
            /// <returns>if okay, returns the parsed content.</returns>
            /// <exception cref="Invalid">if failed to parse.</exception>
            public static Bundle Parse(byte[] fileContent)
            {
                return Pkcs12.Extract(Pkcs12.Load(fileContent));
            }

            /// <summary>Converts this bundle to a single PEM file.</summary>
            /// <returns>PEM contents, with all the certs in the chain + the key.</returns>
            public string AsPem()
            {
                var output = new StringWriter();
                var pemWriter = new PemWriter(output);
                foreach (var cert in this.Chain)
                {
                    pemWriter.WriteObject(cert.Certificate);
                }

                pemWriter.WriteObject(this.PrivateKey);
                return output.ToString();
            }

            /// <summary>Parses the server certificate, extracts the common name (domain(s)).</summary>
            /// <returns>List of the all the CN's, separated with a "_".</returns>
            /// <exception cref="Invalid">if failed to parse.</exception>
            public string GetCommonName()
            {
                var commonName = this.ServerCertificate.SubjectDN.GetValueList(X509Name.CN);
                if (commonName.Count == 0)
                {
                    throw new Invalid("certificate has no CN");
                }

                return string.Join("_", commonName.Cast<string>().ToArray());
            }
        }

        /// <summary>Thrown for any bad input while processing certificates.</summary>
        public class Invalid : Exception
        {
            /// <summary>Initializes a new instance of the <see cref="Invalid"/> class.</summary>
            /// <param name="message">Error message.</param>
            public Invalid(string message)
                : base(message)
            {
            }
        }

        /// <summary>Holds logic for handling Pkcs12 files.</summary>
        internal class Pkcs12
        {
            /// <summary>Try to load a file as a pkcs12 store (with an empty password).</summary>
            /// <param name="fileContent">contents of a file, read as bytes.</param>
            /// <exception cref="Invalid">if failed to load the file as pkcs12 store.</exception>
            /// <returns>A bouncy castle object for this file.</returns>
            public static Pkcs12Store Load(byte[] fileContent)
            {
                if (fileContent.Length == 0)
                {
                    throw new Invalid("empty file");
                }

                var emptyPassword = new char[0];
                var stream = new MemoryStream(fileContent);
                try
                {
                    return new Pkcs12Store(stream, emptyPassword);
                }
                catch (Exception e)
                {
                    throw new Invalid("parse failed: " + e.Message);
                }
            }

            /// <summary>
            /// Create a bundle object from a loaded Pkcs12Store.
            ///
            /// Since pkcs12 is a generic container, this method inspect the contents,
            /// in order to extract all that is needed to serve the domain (cert + key + chain).
            /// </summary>
            /// <exception cref="Invalid">if the store is invalid.</exception>
            /// <param name="pkcs12Store">a bouncy castle object.</param>
            /// <returns>Parsed contents of the store as a Bundle object.</returns>
            public static Bundle Extract(Pkcs12Store pkcs12Store)
            {
                string id;
                var storeKeys = new List<string>();
                var iterator = pkcs12Store.Aliases.GetEnumerator();
                while (iterator.MoveNext())
                {
                    var alias = (string)iterator.Current;
                    var keyForAlias = pkcs12Store.GetKey(alias);
                    if (keyForAlias == null)
                    {
                        continue;
                    }

                    storeKeys.Add(alias);
                }

                if (storeKeys.Count != 1)
                {
                    throw new Invalid(string.Format(
                        "{0} out of {1} entries in the Pkcs12Store have a key associated, " +
                        "it should contain exactly 1 key ",
                        storeKeys.Count,
                        pkcs12Store.Count));
                }

                id = storeKeys[0];

                return new Bundle()
                {
                    PrivateKey = pkcs12Store.GetKey(id).Key,
                    ServerCertificate = pkcs12Store.GetCertificate(id).Certificate,
                    Chain = pkcs12Store.GetCertificateChain(id),
                };
            }
        }
    }
}